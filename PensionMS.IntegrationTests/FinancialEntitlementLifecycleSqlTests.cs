using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Moq;
using System.Text.Json;
using PensionMS.Core.Constants;
using PensionMS.Core.DTOs.Common;
using PensionMS.Core.DTOs.MissingDocuments;
using PensionMS.Core.Entities;
using PensionMS.Core.Interfaces;
using PensionMS.Core.Rules.Entitlements;
using PensionMS.Core.Time;
using PensionMS.Infrastructure.Data;
using PensionMS.Infrastructure.Repositories;
using PensionMS.Infrastructure.Services.Audit;
using PensionMS.Infrastructure.Services.Pension.Entitlements;
using PensionMS.Infrastructure.Services.Pension.RetirementFile;
using PensionMS.Testing;

namespace PensionMS.IntegrationTests;

public partial class SettlementReferralPreservationSqlTests
{
    [Fact]
    public async Task WrongHistoricalEffectDay_RejectsDependentSettlement_WithoutChangingHistory()
    {
        var scenario = await SeedAsync("manual");
        int oldId;
        byte[] oldVersion;
        await using (var db = database.OpenContext())
        {
            var old = new FinancialEntitlement { RetireeID = scenario.RetireeId, RankID = scenario.OriginalRankId,
                Amount = 80000, EffectiveDate = YemenTime.TodayDateTime.AddDays(-1) };
            db.Add(old);
            await db.SaveChangesAsync();
            db.Add(new SettlementItem { BatchID = scenario.BatchId, RetireeID = scenario.RetireeId,
                MilitaryNumber = scenario.Number, CurrentRankID = scenario.OriginalRankId, ProcessedRankID = scenario.OriginalRankId,
                ExecutedAt = YemenTime.StartUtc(YemenTime.Today), ExecutedByUserID = scenario.ActorId,
                FinancialEntitlementID = old.EntitlementID });
            await db.SaveChangesAsync();
            oldId = old.EntitlementID;
            oldVersion = old.RowVersion!;
        }

        await using (var db = database.OpenContext(Audit(scenario.ActorId)))
        using (var unit = new UnitOfWork(db))
        {
            var result = await Service(unit, db).ExecuteItemAsync(new()
                { SettlementItemID = scenario.ItemId, RetireeID = scenario.RetireeId }, scenario.ActorId);
            Assert.False(result.IsSuccess);
            Assert.Contains("موثوق", result.Message);
        }

        await using var verify = database.OpenContext();
        Assert.Equal(2, await verify.FinancialEntitlements.CountAsync(e => e.RetireeID == scenario.RetireeId));
        var oldEffect = await verify.FinancialEntitlements.FindAsync(oldId);
        Assert.Equal(oldVersion, oldEffect!.RowVersion);
        Assert.Null((await verify.SettlementItems.FindAsync(scenario.ItemId))!.ExecutedAt);
        Assert.False(await verify.ImmutableAuditLogs.AnyAsync(a => a.ActorId == scenario.ActorId));
        Assert.False(await verify.Notifications.AnyAsync(n => n.ActorID == scenario.ActorId));
    }

    [Fact]
    public async Task CurrentSelection_PaysNewestRowEffectiveDuringMonth_EvenWhenItEndedInsideIt()
    {
        var scenario = await SeedAsync("manual");
        await using (var db = database.OpenContext())
        using (var unit = new UnitOfWork(db))
            Assert.True(await ApplyAsync(unit, db, scenario, "manual"));

        int retireeId;
        await using (var db = database.OpenContext())
        {
            retireeId = await db.Retirees.Where(r => r.MilitaryNumber == scenario.Number)
                .Select(r => r.RetireeID).SingleAsync();
            var ms = new DateOnly(YemenTime.Today.Year, YemenTime.Today.Month, 1);
            var olderRows = await db.FinancialEntitlements.Where(e => e.RetireeID == retireeId).ToListAsync();
            foreach (var row in olderRows)
            {
                row.EffectiveDate = ms.AddYears(-2).ToDateTime(TimeOnly.MinValue);
                row.EndDate = null;
            }
            db.Add(new FinancialEntitlement
            {
                RetireeID = retireeId,
                Amount = 77777m,
                EffectiveDate = ms.ToDateTime(TimeOnly.MinValue),
                EndDate = ms.AddDays(1).ToDateTime(TimeOnly.MinValue)
            });
            await db.SaveChangesAsync();
        }

        await using var verify = database.OpenContext();
        var rows = verify.FinancialEntitlements.Where(e => e.RetireeID == retireeId);
        // الأجدد الفعّال ضمن الشهر يدفع الشهر كاملاً وإن انتهى وسطه؛ والسجل الأقدم المفتوح لا يعود بديلاً عنه.
        Assert.Equal(77777m, (await FinancialEntitlementQueries.SelectForMonth(rows, YemenTime.Today)
            .SingleAsync()).Amount);
        using var unitOfWork = new UnitOfWork(verify);
        var selection = (await FinancialWriter(unitOfWork, verify)
            .GetActiveByRetireeIdAsync(retireeId, YemenTime.Today)).Data!;
        Assert.Equal(PensionMS.Core.DTOs.Financial.FinancialEntitlementSelectionState.Active, selection.State);
        Assert.Equal(77777m, selection.Entitlement!.Amount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReferralAndSettlementOnSameDay_RetainBothOrRollbackAnIdenticalKey(bool identical)
    {
        var scenario = await SeedAsync("individual");
        await using (var db = database.OpenContext())
        {
            (await db.MinistryApprovalItems.FindAsync(scenario.ApprovalId))!.RetirementDate = YemenTime.Today;
            if (identical) (await db.SettlementItems.FindAsync(scenario.ItemId))!.ProcessedRankID = scenario.OriginalRankId;
            await db.SaveChangesAsync();
        }

        await using (var db = database.OpenContext(Audit(scenario.ActorId)))
        using (var unit = new UnitOfWork(db))
        {
            var result = await Ministry(unit, Service(unit, db)).ProcessItemAsync(scenario.ApprovalId, scenario.ActorId);
            Assert.Equal(!identical, result.IsSuccess);
            if (identical) Assert.Contains("مطابق", result.Message);
        }

        await using var verify = database.OpenContext();
        var approval = await verify.MinistryApprovalItems.FindAsync(scenario.ApprovalId);
        var item = await verify.SettlementItems.FindAsync(scenario.ItemId);
        Assert.Equal(!identical, approval!.IsProcessed);
        if (identical)
        {
            Assert.False(await verify.Retirees.AnyAsync(r => r.MilitaryNumber == scenario.Number));
            Assert.Null(item!.ExecutedAt);
            Assert.Null(item.FinancialEntitlementID);
            Assert.False(await verify.ImmutableAuditLogs.AnyAsync(a => a.ActorId == scenario.ActorId));
            Assert.False(await verify.Notifications.AnyAsync(n => n.ActorID == scenario.ActorId));
            return;
        }

        var rows = await verify.FinancialEntitlements.Where(e => e.RetireeID == item!.RetireeID)
            .OrderBy(e => e.EntitlementID).ToListAsync();
        Assert.Equal(new decimal[] { 90000, 120000 }, rows.Select(e => e.Amount));
        Assert.All(rows, e => Assert.Equal(YemenTime.TodayDateTime, e.EffectiveDate));
        Assert.Equal(rows[0].EffectiveDate, rows[0].EndDate);
        Assert.Null(rows[1].EndDate);
        Assert.Equal(rows[1].EntitlementID, item!.FinancialEntitlementID);
        Assert.Equal(rows[1].EntitlementID, FinancialEntitlementQueries.SelectForMonth(rows, YemenTime.Today)!.EntitlementID);
    }

    [Fact]
    public async Task ReplayEarlierSameDaySource_UsesItsLink_AfterAnotherSourceAndPriceChange()
    {
        var scenario = await SeedAsync("manual");
        await using (var db = database.OpenContext())
        using (var unit = new UnitOfWork(db))
            Assert.True(await ApplyAsync(unit, db, scenario, "manual"));
        int nextId;
        await using (var db = database.OpenContext())
        {
            var next = new SettlementItem { Batch = new SettlementsBatch { CreatedByUserID = scenario.ActorId },
                MilitaryNumber = scenario.Number,
                CurrentRankID = scenario.OriginalRankId,
                ProcessedRank = new Rank { RankName = "لاحقة " + scenario.Number, RankLevel = 10, BaseSalary = 150000 } };
            db.Add(next);
            await db.SaveChangesAsync();
            nextId = next.SettlementItemID;
        }
        await using (var db = database.OpenContext())
        using (var unit = new UnitOfWork(db))
            Assert.True((await Service(unit, db).ExecuteItemAsync(new()
                { SettlementItemID = nextId, RetireeID = scenario.RetireeId }, scenario.ActorId)).IsSuccess);

        int firstEffectId;
        byte[] firstVersion;
        int[] counts;
        await using (var db = database.OpenContext())
        {
            var source = await db.SettlementItems.FindAsync(scenario.ItemId);
            firstEffectId = source!.FinancialEntitlementID!.Value;
            firstVersion = (await db.FinancialEntitlements.FindAsync(firstEffectId))!.RowVersion!;
            (await db.Ranks.FindAsync(source.ProcessedRankID))!.BaseSalary = 0;
            await db.SaveChangesAsync();
            counts = await EffectCounts(db);
        }
        await using (var db = database.OpenContext(new RejectAnySave()))
        using (var unit = new UnitOfWork(db))
            Assert.True(await ApplyAsync(unit, db, scenario, "manual"));

        await using var verify = database.OpenContext();
        Assert.Equal(counts, await EffectCounts(verify));
        var first = await verify.FinancialEntitlements.FindAsync(firstEffectId);
        Assert.Equal(firstVersion, first!.RowVersion);
        Assert.Equal(120000m, first.Amount);
        Assert.Equal(first.EffectiveDate, first.EndDate);
        var current = await FinancialEntitlementQueries.SelectForMonth(verify.FinancialEntitlements, YemenTime.Today)
            .SingleAsync(e => e.RetireeID == scenario.RetireeId);
        Assert.Equal(150000m, current.Amount);
        Assert.Equal(3, await verify.FinancialEntitlements.CountAsync(e => e.RetireeID == scenario.RetireeId));
    }

    [Theory]
    [InlineData("financial")]
    [InlineData("audit")]
    [InlineData("outbox")]
    public async Task FormalEnd_SaveFailureRollsBackPeriodReviewHoldAuditAndOutbox_ThenRetries(string stage)
    {
        var scenario = await SeedAsync("manual");
        int id;
        byte[] version;
        await using (var db = database.OpenContext())
        {
            var row = await db.FinancialEntitlements.SingleAsync(e => e.RetireeID == scenario.RetireeId);
            id = row.EntitlementID;
            version = row.RowVersion!;
        }
        var failure = new FailFormalEndSave(stage);
        await using (var db = database.OpenContext(Audit(scenario.ActorId), failure))
        using (var unit = new UnitOfWork(db))
        {
            await Assert.ThrowsAsync<InjectedSaveFailure>(() => FinancialWriter(unit, db)
                .EndAsync(id, YemenTime.TodayDateTime, scenario.ActorId));
            Assert.True(failure.Triggered);
            Assert.False(unit.HasActiveTransaction);
        }
        await using (var db = database.OpenContext())
        {
            var row = await db.FinancialEntitlements.FindAsync(id);
            Assert.Null(row!.EndDate);
            Assert.Equal(version, row.RowVersion);
            var file = await db.RetirementFiles.SingleAsync(f => f.RetireeID == scenario.RetireeId);
            Assert.Equal(FileStatusConstants.Active, file.StatusID);
            Assert.Equal(FileReviewStatus.Approved, file.ReviewStatus);
            Assert.Null(file.LastReviewedFileState);
            Assert.False(await db.FileReviewItems.AnyAsync(i => i.RetirementFileID == file.FileID));
            Assert.False(await db.PensionSuspensions.AnyAsync(h => h.FileID == file.FileID));
            Assert.False(await db.ImmutableAuditLogs.AnyAsync(a => a.ActorId == scenario.ActorId));
            Assert.False(await db.AuditLogs.AnyAsync(a => a.UserID == scenario.ActorId));
            Assert.False(await db.Notifications.AnyAsync(n => n.ActorID == scenario.ActorId));
            Assert.False(await db.Set<NotificationOutbox>().AnyAsync(o => o.Notification.ActorID == scenario.ActorId));
        }
        await using (var db = database.OpenContext(Audit(scenario.ActorId)))
        using (var unit = new UnitOfWork(db))
            Assert.True((await FinancialWriter(unit, db).EndAsync(id, YemenTime.TodayDateTime, scenario.ActorId)).IsSuccess);

        await using var verify = database.OpenContext();
        var ended = await verify.FinancialEntitlements.FindAsync(id);
        Assert.Equal(YemenTime.TodayDateTime, ended!.EndDate);
        Assert.Contains("إنهاء رسمي", ended.Notes);
        Assert.Single(await verify.ImmutableAuditLogs.Where(a => a.EntityId == id && a.Action == "EndFinancialEntitlement").ToListAsync());
        var reviewed = await verify.RetirementFiles.SingleAsync(f => f.RetireeID == scenario.RetireeId);
        Assert.Equal(FileReviewStatus.PendingReview, reviewed.ReviewStatus);
        Assert.True(await verify.PensionSuspensions.AnyAsync(h => h.FileID == reviewed.FileID));
        Assert.True(await verify.Set<NotificationOutbox>().AnyAsync(o => o.Notification.ActorID == scenario.ActorId));
    }

    [Fact]
    public async Task ConcurrentFormalEnd_OnlyOneCommits_AndNestedEndDoesNotCommitItsOwner()
    {
        var scenario = await SeedAsync("manual");
        int id;
        await using (var db = database.OpenContext())
            id = await db.FinancialEntitlements.Where(e => e.RetireeID == scenario.RetireeId).Select(e => e.EntitlementID).SingleAsync();
        await using (var db = database.OpenContext())
        using (var unit = new UnitOfWork(db))
        {
            await unit.BeginTransactionAsync();
            Assert.True((await FinancialWriter(unit, db).EndAsync(id, YemenTime.TodayDateTime, scenario.ActorId)).IsSuccess);
            Assert.True(unit.HasActiveTransaction);
            await unit.RollbackAsync();
        }
        await using (var db = database.OpenContext())
        {
            Assert.Null((await db.FinancialEntitlements.FindAsync(id))!.EndDate);
            Assert.False(await db.ImmutableAuditLogs.AnyAsync(a => a.ActorId == scenario.ActorId));
        }

        async Task<bool> End()
        {
            await using var db = database.OpenContext();
            using var unit = new UnitOfWork(db);
            return (await FinancialWriter(unit, db).EndAsync(id, YemenTime.TodayDateTime, scenario.ActorId)).IsSuccess;
        }
        var results = await Task.WhenAll(End(), End());
        Assert.Single(results.Where(success => success));
        Assert.Single(results.Where(success => !success));
        await using var verify = database.OpenContext();
        Assert.Single(await verify.ImmutableAuditLogs.Where(a => a.EntityId == id && a.Action == "EndFinancialEntitlement").ToListAsync());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task FinancialReview_ApprovesWholeFileOrItems_WithoutChangingMoneyOrIndependentHold(bool end, bool byItem)
    {
        var scenario = await SeedFinancialReviewAsync();
        var effectId = await ApplyReviewedChangeAsync(scenario, end);
        var proof = await FinancialProofAsync(scenario.Source.RetireeId);
        await AssertFinancialReviewAsync(scenario, FileReviewStatus.PendingReview);
        await using (var db = database.OpenContext(Audit(scenario.Source.ActorId)))
        using (var unit = new UnitOfWork(db))
        {
            var review = FinancialReview(unit, scenario.FileId);
            var diff = await review.GetReviewDiffAsync(scenario.FileId);
            Assert.True(diff.IsSuccess, diff.Message);
            var fields = diff.Data!.Sections.Where(s => s.SectionType == nameof(FinancialEntitlement))
                .SelectMany(s => s.FieldChanges).ToArray();
            Assert.NotEmpty(fields);
            Assert.All(fields, f => Assert.Equal(FileReviewItemStatusConstants.Pending, f.ItemStatus));
            var ids = fields.Select(f => f.ItemId ?? throw new InvalidOperationException("بند مالي بلا هوية مراجعة")).ToArray();
            var changes = await db.FileReviewItems.AsNoTracking().Where(i => ids.Contains(i.ItemID)).ToListAsync();
            Assert.Contains(changes, i => i.EntityID == effectId && i.FieldChangesJson!.Contains(end
                ? nameof(FinancialEntitlement.EndDate) : nameof(FinancialEntitlement.RankID)));
            if (!end) Assert.Contains(changes, i => i.EntityID == scenario.BaselineId &&
                i.FieldChangesJson!.Contains(nameof(FinancialEntitlement.EndDate)));
            if (byItem)
            {
                for (var index = 0; index < ids.Length; index++)
                {
                    var result = await review.ApproveItemAsync(ids[index], scenario.Source.ActorId);
                    Assert.True(result.IsSuccess, result.Message);
                    if (index < ids.Length - 1)
                        await AssertFinancialReviewAsync(scenario, FileReviewStatus.PendingReview);
                }
            }
            else
            {
                var result = await review.ApproveReviewAsync(scenario.FileId, scenario.Source.ActorId);
                Assert.True(result.IsSuccess, result.Message);
            }
        }
        await AssertFinancialReviewAsync(scenario, FileReviewStatus.Approved);
        Assert.Equal(proof, await FinancialProofAsync(scenario.Source.RetireeId));
        await using var verified = database.OpenContext();
        var file = await verified.RetirementFiles.FindAsync(scenario.FileId);
        var snapshot = ApprovedPensionSnapshot.Read(file!.LastReviewedFileState);
        Assert.NotNull(snapshot?.ApprovedAtUtc);
        var savedEffect = Assert.Single(snapshot!.Entitlements.Where(e => e.EntitlementID == effectId));
        Assert.Equal(end ? 90000m : 120000m, savedEffect.Amount);
        Assert.Equal(end ? YemenTime.TodayDateTime : (DateTime?)null, savedEffect.EndDate);
        using var verificationUnit = new UnitOfWork(verified);
        Assert.Equal(end ? scenario.BaselineId : effectId,
            (await FinancialWriter(verificationUnit, verified).GetActiveByRetireeIdAsync(scenario.Source.RetireeId, YemenTime.Today)).Data!.Entitlement!.EntitlementID);
        await AssertReviewedReplayAsync(scenario, end, FileReviewStatus.Approved);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FinancialReview_RejectionPreservesCommittedSettlement_AndReplayHasNoEffects(bool byItem)
    {
        var scenario = await SeedFinancialReviewAsync();
        await ApplyReviewedChangeAsync(scenario, end: false);
        var proof = await FinancialProofAsync(scenario.Source.RetireeId);
        await using (var db = database.OpenContext(Audit(scenario.Source.ActorId)))
        using (var unit = new UnitOfWork(db))
        {
            var review = FinancialReview(unit, scenario.FileId);
            if (byItem)
            {
                var diff = (await review.GetReviewDiffAsync(scenario.FileId)).Data!;
                foreach (var item in diff.Sections.SelectMany(s => s.FieldChanges))
                {
                    var itemId = item.ItemId ?? throw new InvalidOperationException("بند بلا هوية مراجعة");
                    var rejected = await review.RejectItemAsync(itemId, scenario.Source.ActorId, "رفض اختباري");
                    Assert.True(rejected.IsSuccess, rejected.Message);
                }
            }
            else Assert.True((await review.RejectReviewAsync(scenario.FileId, scenario.Source.ActorId, "رفض اختباري")).IsSuccess);
        }
        await AssertFinancialReviewAsync(scenario, FileReviewStatus.Rejected);
        Assert.Equal(proof, await FinancialProofAsync(scenario.Source.RetireeId));
        await using (var db = database.OpenContext())
            Assert.Equal(scenario.ApprovedState, (await db.RetirementFiles.FindAsync(scenario.FileId))!.LastReviewedFileState);
        await AssertReviewedReplayAsync(scenario, end: false, FileReviewStatus.Rejected);
    }

    [Fact]
    public async Task FinancialReview_ApprovalJoinsOwnerRollback_ThenRetriesWithoutTouchingCommittedEffect()
    {
        var scenario = await SeedFinancialReviewAsync();
        await ApplyReviewedChangeAsync(scenario, end: false);
        var proof = await FinancialProofAsync(scenario.Source.RetireeId);
        await using (var db = database.OpenContext(Audit(scenario.Source.ActorId)))
        using (var unit = new UnitOfWork(db))
        {
            await unit.BeginTransactionAsync();
            var result = await FinancialReview(unit, scenario.FileId).ApproveReviewAsync(scenario.FileId, scenario.Source.ActorId);
            Assert.True(result.IsSuccess, result.Message);
            Assert.True(unit.HasActiveTransaction);
            Assert.Equal(FileReviewStatus.Approved, (await db.RetirementFiles.FindAsync(scenario.FileId))!.ReviewStatus);
            await unit.RollbackAsync();
        }
        await AssertFinancialReviewAsync(scenario, FileReviewStatus.PendingReview);
        await using (var db = database.OpenContext())
        {
            Assert.Equal(scenario.ApprovedState, (await db.RetirementFiles.FindAsync(scenario.FileId))!.LastReviewedFileState);
            Assert.All(await db.FileReviewItems.Where(i => i.RetirementFileID == scenario.FileId &&
                i.SectionType == nameof(FinancialEntitlement)).ToListAsync(), i => Assert.Equal(FileReviewItemStatusConstants.Pending, i.Status));
        }
        Assert.Equal(proof, await FinancialProofAsync(scenario.Source.RetireeId));
        await using (var db = database.OpenContext(Audit(scenario.Source.ActorId)))
        using (var unit = new UnitOfWork(db))
            Assert.True((await FinancialReview(unit, scenario.FileId).ApproveReviewAsync(scenario.FileId, scenario.Source.ActorId)).IsSuccess);
        await AssertFinancialReviewAsync(scenario, FileReviewStatus.Approved);
        Assert.Equal(proof, await FinancialProofAsync(scenario.Source.RetireeId));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FinancialReview_ConcurrentEndAndApproval_RespectFileLockInBothOrders(bool endFirst)
    {
        var scenario = await SeedFinancialReviewAsync();
        var effectId = await ApplyReviewedChangeAsync(scenario, end: false);
        // The scoped owner read can wait on the changed file before the writer reaches its explicit lock.
        var attempted = new RetirementLifecycleSqlTests.LockAttempt(endFirst ? null : "[FinancialEntitlements]");
        await using var firstDb = database.OpenContext(Audit(scenario.Source.ActorId));
        await using var secondDb = database.OpenContext(Audit(scenario.Source.ActorId), attempted);
        using var first = new UnitOfWork(firstDb);
        using var second = new UnitOfWork(secondDb);
        await first.BeginTransactionAsync();
        await first.LockFileReviewAsync(scenario.FileId);
        var firstResult = endFirst
            ? await FinancialWriter(first, firstDb).EndAsync(effectId, YemenTime.TodayDateTime, scenario.Source.ActorId)
            : await FinancialReview(first, scenario.FileId).ApproveReviewAsync(scenario.FileId, scenario.Source.ActorId);
        Assert.True(firstResult.IsSuccess, firstResult.Message);
        Task<ApiResponse<bool>> waiting = endFirst
            ? FinancialReview(second, scenario.FileId).ApproveReviewAsync(scenario.FileId, scenario.Source.ActorId)
            : FinancialWriter(second, secondDb).EndAsync(effectId, YemenTime.TodayDateTime, scenario.Source.ActorId);
        try
        {
            await attempted.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(waiting.IsCompleted);
        }
        finally
        {
            await first.CommitAsync();
            await waiting.WaitAsync(TimeSpan.FromSeconds(20));
        }
        var result = await waiting.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.True(result.IsSuccess, result.Message);
        await AssertFinancialReviewAsync(scenario, endFirst ? FileReviewStatus.Approved : FileReviewStatus.PendingReview);
        await using var verify = database.OpenContext();
        var effect = await verify.FinancialEntitlements.FindAsync(effectId);
        Assert.Equal(120000m, effect!.Amount);
        Assert.Equal(YemenTime.TodayDateTime, effect.EndDate);
        Assert.Contains("إنهاء رسمي", effect.Notes);
        Assert.Equal(effectId, (await verify.SettlementItems.FindAsync(scenario.Source.ItemId))!.FinancialEntitlementID);
        Assert.Equal(2, await verify.FinancialEntitlements.CountAsync(e => e.RetireeID == scenario.Source.RetireeId));
        var file = await verify.RetirementFiles.FindAsync(scenario.FileId);
        var approvedEffect = ApprovedPensionSnapshot.Read(file!.LastReviewedFileState)!.Entitlements.Single(e => e.EntitlementID == effectId);
        Assert.Equal(endFirst ? YemenTime.TodayDateTime : (DateTime?)null, approvedEffect.EndDate);
        Assert.Single(await verify.ImmutableAuditLogs.Where(a => a.EntityId == effectId && a.Action == "EndFinancialEntitlement").ToListAsync());
    }

    private async Task<FinancialReviewScenario> SeedFinancialReviewAsync()
    {
        var source = await SeedAsync("manual");
        await using var db = database.OpenContext(Audit(source.ActorId));
        using var unit = new UnitOfWork(db);
        var file = await db.RetirementFiles.SingleAsync(f => f.RetireeID == source.RetireeId);
        var independent = new PensionSuspension { FileID = file.FileID, CreatedByUserID = source.ActorId,
            SuspensionDate = DateTime.UtcNow, SuspensionSource = "إداري", SuspensionReason = "سبب مستقل اختباري",
            Status = SuspensionStatusConstants.Active };
        db.AddRange(independent, new SalaryRecipient { FileID = file.FileID, RetireeID = source.RetireeId,
            RecipientType = "المتقاعد", SharePercent = 100, StartDate = YemenTime.TodayDateTime.AddYears(-1) });
        await db.SaveChangesAsync();
        var approved = await FinancialReview(unit, file.FileID).ApproveReviewAsync(file.FileID, source.ActorId);
        Assert.True(approved.IsSuccess, approved.Message);
        Assert.Equal(FileReviewStatus.Approved, file.ReviewStatus);
        Assert.NotNull(ApprovedPensionSnapshot.Read(file.LastReviewedFileState)?.ApprovedAtUtc);
        var baselineId = await db.FinancialEntitlements.Where(e => e.RetireeID == source.RetireeId).Select(e => e.EntitlementID).SingleAsync();
        return new(source, file.FileID, baselineId, independent.SuspensionID, file.LastReviewedFileState!);
    }

    private static FileReviewService FinancialReview(IUnitOfWork unit, int fileId)
    {
        var missing = new Mock<IMissingDocumentService>();
        missing.Setup(m => m.GetRequiredPairsAsync(fileId)).ReturnsAsync(new List<AutoDetectedMissingDocumentDto>());
        return new(unit, TestPensionAccess.All(unit), missing.Object);
    }

    private async Task<int> ApplyReviewedChangeAsync(FinancialReviewScenario scenario, bool end)
    {
        await using (var db = database.OpenContext(Audit(scenario.Source.ActorId)))
        using (var unit = new UnitOfWork(db))
        {
            if (end)
            {
                var result = await FinancialWriter(unit, db).EndAsync(scenario.BaselineId, YemenTime.TodayDateTime, scenario.Source.ActorId);
                Assert.True(result.IsSuccess, result.Message);
            }
            else Assert.True(await ApplyAsync(unit, db, scenario.Source, "manual"));
        }
        await using var verify = database.OpenContext();
        var source = (await verify.SettlementItems.FindAsync(scenario.Source.ItemId))!;
        var id = end ? scenario.BaselineId : source.FinancialEntitlementID!.Value;
        var effect = (await verify.FinancialEntitlements.FindAsync(id))!;
        (await verify.Ranks.FindAsync(effect.RankID))!.BaseSalary = 999999;
        await verify.SaveChangesAsync();
        return id;
    }

    private async Task AssertFinancialReviewAsync(FinancialReviewScenario scenario, FileReviewStatus status)
    {
        await using var db = database.OpenContext();
        var file = (await db.RetirementFiles.FindAsync(scenario.FileId))!;
        Assert.Equal(status, file.ReviewStatus);
        Assert.Equal(status == FileReviewStatus.Approved ? FileStatusConstants.Active : FileStatusConstants.Pending, file.StatusID);
        var holds = await db.PensionSuspensions.Where(h => h.FileID == scenario.FileId &&
            h.Status == SuspensionStatusConstants.Active && h.SuspensionSource == RetirementReviewConstants.SuspensionSource).ToListAsync();
        if (status == FileReviewStatus.Approved) Assert.Empty(holds);
        else Assert.Single(holds);
        var independent = (await db.PensionSuspensions.FindAsync(scenario.IndependentHoldId))!;
        Assert.Equal(SuspensionStatusConstants.Active, independent.Status);
        Assert.Null(independent.EndDate);
        Assert.Null(independent.EndedByUserID);
    }

    private async Task<(string FinancialRows, string SettlementSources)> FinancialProofAsync(int retireeId)
    {
        await using var db = database.OpenContext();
        var rows = await db.FinancialEntitlements.AsNoTracking().Where(e => e.RetireeID == retireeId)
            .OrderBy(e => e.EntitlementID).ToListAsync();
        var sources = await db.SettlementItems.AsNoTracking().Where(s => s.RetireeID == retireeId)
            .OrderBy(s => s.SettlementItemID).Select(s => new { s.SettlementItemID, s.RetireeID,
                s.FinancialEntitlementID, s.ExecutedAt, s.ExecutedByUserID, s.RowVersion }).ToListAsync();
        return (JsonSerializer.Serialize(rows.Select(e => new FinancialReadProof(e.EntitlementID, e.RankID, e.Amount, e.EffectiveDate,
            e.EndDate, e.Notes, Convert.ToHexString(e.RowVersion!)))), JsonSerializer.Serialize(sources));
    }

    private async Task AssertReviewedReplayAsync(FinancialReviewScenario scenario, bool end, FileReviewStatus status)
    {
        var proof = await FinancialProofAsync(scenario.Source.RetireeId);
        int[] counts;
        byte[] itemVersion;
        await using (var db = database.OpenContext())
        {
            itemVersion = (await db.SettlementItems.FindAsync(scenario.Source.ItemId))!.RowVersion!;
            counts = await EffectCounts(db);
        }
        await using (var db = database.OpenContext(Audit(scenario.Source.ActorId), new RejectAnySave()))
        using (var unit = new UnitOfWork(db))
        {
            if (end)
            {
                var result = await FinancialWriter(unit, db).EndAsync(scenario.BaselineId, YemenTime.TodayDateTime, scenario.Source.ActorId);
                Assert.False(result.IsSuccess);
                Assert.Contains("منتهٍ", result.Message);
            }
            else Assert.True(await ApplyAsync(unit, db, scenario.Source, "manual"));
        }
        await using var verify = database.OpenContext();
        Assert.Equal(counts, await EffectCounts(verify));
        Assert.Equal(itemVersion, (await verify.SettlementItems.FindAsync(scenario.Source.ItemId))!.RowVersion);
        Assert.Equal(proof, await FinancialProofAsync(scenario.Source.RetireeId));
        await AssertFinancialReviewAsync(scenario, status);
    }

    private sealed record FinancialReviewScenario(Scenario Source, int FileId, int BaselineId, int IndependentHoldId, string ApprovedState);
    private sealed record FinancialReadProof(int Id, int? RankId, decimal Amount, DateTime Start, DateTime? End, string? Notes, string Version);

    private static FinancialEntitlementService FinancialWriter(IUnitOfWork unit, PensionDbContext db) =>
        new(unit, Notifications(unit), new ImmutableAuditService(db), TestPensionAccess.All(unit));

    private sealed class FailFormalEndSave(string stage) : SaveChangesInterceptor
    {
        public bool Triggered { get; private set; }

        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default)
        {
            var db = eventData.Context!;
            var reached = stage switch
            {
                "financial" => db.ChangeTracker.Entries<FinancialEntitlement>()
                    .Any(e => e.Entity.Notes?.Contains("إنهاء رسمي") == true),
                "audit" => db.ChangeTracker.Entries<ImmutableAuditLog>().Any(e => e.Entity.Action == "EndFinancialEntitlement"),
                "outbox" => db.ChangeTracker.Entries<NotificationOutbox>().Any(),
                _ => throw new ArgumentOutOfRangeException(nameof(stage))
            };
            if (reached) { Triggered = true; throw new InjectedSaveFailure(); }
            return new(result);
        }
    }
}
