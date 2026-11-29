using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PensionMS.API.Interceptors;
using PensionMS.Core.Constants;
using PensionMS.Core.Entities;
using PensionMS.Core.Time;
using PensionMS.Infrastructure.Repositories;
using PensionMS.Infrastructure.Services.Security;

namespace PensionMS.IntegrationTests;

public partial class SettlementReferralPreservationSqlTests
{
    public static IEnumerable<object[]> EntrySaveFailures() =>
        from entry in new[] { "manual", "import", "upload", "individual", "bulk" }
        from stage in new[] { "financial", "execution", "audit", "outbox" }
        select new object[] { entry, stage };

    [Theory]
    [MemberData(nameof(EntrySaveFailures))]
    public async Task ProductionWriter_EachSaveFailure_RollsBackAllEffects_ThenRetries(string entry, string stage)
    {
        var scenario = await SeedAsync(entry);
        var fault = new FailAtStage(stage);
        await using (var db = database.OpenContext(Audit(scenario.ActorId), fault))
        using (var unit = new UnitOfWork(db))
        {
            var success = false;
            try { success = await ApplyAsync(unit, db, scenario, entry); }
            catch (InjectedSaveFailure) { }
            Assert.True(fault.Triggered);
            Assert.False(success);
        }
        await using (var verify = database.OpenContext())
        {
            var retiree = await verify.Retirees.AsNoTracking().SingleOrDefaultAsync(r => r.MilitaryNumber == scenario.Number);
            Assert.Equal(scenario.RetireeId != 0, retiree != null);
            if (retiree != null)
            {
                var effect = Assert.Single(await verify.FinancialEntitlements.Where(e => e.RetireeID == retiree.RetireeID).ToListAsync());
                Assert.Equal(90000m, effect.Amount);
                Assert.Null(effect.EndDate);
                var file = await verify.RetirementFiles.SingleAsync(f => f.RetireeID == retiree.RetireeID);
                Assert.Equal(FileStatusConstants.Active, file.StatusID);
                Assert.Equal(FileReviewStatus.Approved, file.ReviewStatus);
                Assert.Null(file.LastReviewedFileState);
                Assert.False(await verify.FileReviewItems.AnyAsync(r => r.RetirementFileID == file.FileID));
                Assert.False(await verify.PensionSuspensions.AnyAsync(h => h.FileID == file.FileID));
            }
            var sources = await verify.SettlementItems.Where(s => s.MilitaryNumber == scenario.Number).ToListAsync();
            if (entry is "import" or "upload") Assert.Empty(sources);
            else
            {
                var source = Assert.Single(sources);
                Assert.Null(source.ExecutedAt);
                Assert.Null(source.FinancialEntitlementID);
            }
            Assert.False(await verify.ImmutableAuditLogs.AnyAsync(a => a.ActorId == scenario.ActorId));
            Assert.False(await verify.AuditLogs.AnyAsync(a => a.UserID == scenario.ActorId));
            Assert.False(await verify.Notifications.AnyAsync(n => n.ActorID == scenario.ActorId));
            Assert.False(await verify.Set<NotificationOutbox>().AnyAsync(o => o.Notification.ActorID == scenario.ActorId));
            Assert.Equal(scenario.RetireeId != 0, (await verify.MinistryApprovalItems.FindAsync(scenario.ApprovalId))!.IsProcessed);
        }
        await using var retry = database.OpenContext(Audit(scenario.ActorId));
        using var retryUnit = new UnitOfWork(retry);
        Assert.True(await ApplyAsync(retryUnit, retry, scenario, entry));
        await using var persisted = database.OpenContext();
        var savedItem = await persisted.SettlementItems.SingleAsync(i => i.MilitaryNumber == scenario.Number);
        Assert.NotNull(savedItem.FinancialEntitlementID);
        Assert.Equal(2, await persisted.FinancialEntitlements.CountAsync(e => e.RetireeID == savedItem.RetireeID));
        Assert.Single(await persisted.ImmutableAuditLogs.Where(a => a.EntityType == nameof(SettlementItem) && a.EntityId == savedItem.SettlementItemID).ToListAsync());
        Assert.True(await persisted.Set<NotificationOutbox>().AnyAsync(o => o.Notification.ActorID == scenario.ActorId));
    }

    [Fact]
    public async Task CommittedReplay_AfterPriceAndEndChange_HasNoSaveAuditReviewHoldOrNotification()
    {
        var scenario = await SeedAsync("manual");
        await using (var db = database.OpenContext(Audit(scenario.ActorId)))
        using (var unit = new UnitOfWork(db))
            Assert.True(await ApplyAsync(unit, db, scenario, "manual"));
        byte[] itemVersion, effectVersion;
        int effectId;
        int[] counts;
        await using (var db = database.OpenContext())
        {
            var source = await db.SettlementItems.FindAsync(scenario.ItemId);
            effectId = source!.FinancialEntitlementID!.Value;
            var effect = await db.FinancialEntitlements.FindAsync(effectId);
            effect!.EndDate = effect.EffectiveDate;
            (await db.Ranks.FindAsync(source.ProcessedRankID))!.BaseSalary = 0;
            await db.SaveChangesAsync();
            itemVersion = source.RowVersion!;
            effectVersion = effect.RowVersion!;
            counts = await EffectCounts(db);
        }
        await using (var db = database.OpenContext(Audit(scenario.ActorId), new RejectAnySave()))
        using (var unit = new UnitOfWork(db))
            Assert.True(await ApplyAsync(unit, db, scenario, "manual"));
        await using var verify = database.OpenContext();
        Assert.Equal(counts, await EffectCounts(verify));
        var item = await verify.SettlementItems.FindAsync(scenario.ItemId);
        Assert.Equal(effectId, item!.FinancialEntitlementID);
        Assert.Equal(itemVersion, item.RowVersion);
        var saved = await verify.FinancialEntitlements.FindAsync(effectId);
        Assert.Equal(effectVersion, saved!.RowVersion);
        Assert.Equal(120000m, saved.Amount);
        Assert.Equal(saved.EffectiveDate, saved.EndDate);
    }

    [Fact]
    public async Task DifferentSources_ConcurrentSameKey_OnlyOneCommits()
    {
        var scenario = await SeedAsync("manual");
        int secondId;
        await using (var db = database.OpenContext())
        {
            var first = await db.SettlementItems.FindAsync(scenario.ItemId);
            var second = new SettlementItem { BatchID = first!.BatchID, MilitaryNumber = scenario.Number,
                CurrentRankID = first.CurrentRankID, ProcessedRankID = first.ProcessedRankID };
            db.Add(second);
            await db.SaveChangesAsync();
            secondId = second.SettlementItemID;
        }
        async Task<bool> Run(int itemId)
        {
            await using var db = database.OpenContext(Audit(scenario.ActorId));
            using var unit = new UnitOfWork(db);
            var response = await Service(unit, db).ExecuteItemAsync(new() { RetireeID = scenario.RetireeId, SettlementItemID = itemId }, scenario.ActorId);
            return response.IsSuccess;
        }
        var outcomes = await Task.WhenAll(Run(scenario.ItemId), Run(secondId));
        Assert.Single(outcomes.Where(v => v));
        Assert.Single(outcomes.Where(v => !v));
        await using var verify = database.OpenContext();
        var items = await verify.SettlementItems.Where(i => i.SettlementItemID == scenario.ItemId || i.SettlementItemID == secondId).ToListAsync();
        Assert.Single(items.Where(i => i.ExecutedAt != null && i.FinancialEntitlementID != null));
        Assert.Single(items.Where(i => i.ExecutedAt == null && i.FinancialEntitlementID == null));
        Assert.Equal(2, await verify.FinancialEntitlements.CountAsync(e => e.RetireeID == scenario.RetireeId));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DifferentSources_ConcurrentDifferentRanks_ReevaluateAfterRetireeLockInBothOrders(bool higherFirst)
    {
        var scenario = await SeedAsync("manual");
        int higherId, lowerRankId, higherRankId;
        byte[] pendingLowerVersion;
        await using (var db = database.OpenContext())
        {
            var lower = (await db.SettlementItems.FindAsync(scenario.ItemId))!;
            pendingLowerVersion = lower.RowVersion!.ToArray();
            lowerRankId = lower.ProcessedRankID;
            var higher = new SettlementItem { Batch = new SettlementsBatch { CreatedByUserID = scenario.ActorId,
                    BatchNumber = "تزامن " + scenario.Number, Status = BatchStatusConstants.New }, MilitaryNumber = scenario.Number,
                CurrentRankID = scenario.OriginalRankId, CreatedByUserID = scenario.ActorId,
                ProcessedRank = new Rank { RankName = "تزامن أعلى " + scenario.Number, RankLevel = 10, BaseSalary = 150000 } };
            db.Add(higher);
            await db.SaveChangesAsync();
            higherId = higher.SettlementItemID;
            higherRankId = higher.ProcessedRankID;
        }

        var firstId = higherFirst ? higherId : scenario.ItemId;
        var secondId = higherFirst ? scenario.ItemId : higherId;
        var resource = $"PensionMS:Entitlements:{scenario.RetireeId}";
        var attempted = new RetirementLifecycleSqlTests.LockAttempt(observedLockResource: resource);
        int[] firstCounts;
        Dictionary<int, byte[]?> firstVersions;
        byte[]? firstFileVersion;
        await using (var firstDb = database.OpenContext(Audit(scenario.ActorId)))
        await using (var secondDb = database.OpenContext(Audit(scenario.ActorId), attempted))
        using (var first = new UnitOfWork(firstDb))
        using (var second = new UnitOfWork(secondDb))
        {
            await first.BeginTransactionAsync();
            var result = await Service(first, firstDb).ExecuteItemAsync(new()
                { SettlementItemID = firstId, RetireeID = scenario.RetireeId }, scenario.ActorId);
            Assert.True(result.IsSuccess, result.Message);
            // A successful nested operation must still hold its transaction-owned application lock.
            Assert.True(first.HasActiveTransaction);
            var mode = await firstDb.Database.SqlQuery<string>(
                $"SELECT APPLOCK_MODE('public', {resource}, 'Transaction') AS [Value]").SingleAsync();
            Assert.Equal("Exclusive", mode);
            firstCounts = await EffectCounts(firstDb);
            firstVersions = await firstDb.FinancialEntitlements.AsNoTracking().Where(e => e.RetireeID == scenario.RetireeId)
                .ToDictionaryAsync(e => e.EntitlementID, e => e.RowVersion);
            firstFileVersion = await firstDb.RetirementFiles.AsNoTracking().Where(f => f.RetireeID == scenario.RetireeId)
                .Select(f => f.RowVersion).SingleAsync();

            await secondDb.Database.OpenConnectionAsync();
            var secondSession = ((Microsoft.Data.SqlClient.SqlConnection)secondDb.Database.GetDbConnection()).ServerProcessId;
            var waiting = Service(second, secondDb).ExecuteItemAsync(new()
                { SettlementItemID = secondId, RetireeID = scenario.RetireeId }, scenario.ActorId);
            try
            {
                await attempted.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                // Observe the server-side wait; entering an interceptor alone does not prove SQL has blocked.
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                var blocked = 0;
                while (blocked == 0)
                    blocked = await firstDb.Database.SqlQuery<int>($"""
                        SELECT COUNT(*) AS [Value] FROM sys.dm_exec_requests
                        WHERE session_id = {secondSession} AND database_id = DB_ID()
                          AND blocking_session_id = @@SPID AND wait_type LIKE 'LCK_M_%'
                        """).SingleAsync(timeout.Token);
                Assert.Equal(1, blocked);
                Assert.False(attempted.Acquired.Task.IsCompleted);
                Assert.False(waiting.IsCompleted);
            }
            finally
            {
                await first.CommitAsync();
                await waiting.WaitAsync(TimeSpan.FromSeconds(20));
            }
            await attempted.Acquired.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var secondResult = await waiting;
            Assert.Equal(!higherFirst, secondResult.IsSuccess);
            if (higherFirst) Assert.Contains("تخفض", secondResult.Message);
        }

        int[] successfulIds;
        (string FinancialRows, string SettlementSources) proof;
        await using (var verify = database.OpenContext())
        {
            var sources = await verify.SettlementItems.AsNoTracking()
                .Where(s => s.SettlementItemID == scenario.ItemId || s.SettlementItemID == higherId)
                .OrderBy(s => s.SettlementItemID).ToListAsync();
            var rows = await verify.FinancialEntitlements.AsNoTracking().Where(e => e.RetireeID == scenario.RetireeId)
                .OrderBy(e => e.EffectiveDate).ThenBy(e => e.EntitlementID).ToListAsync();
            Assert.Equal(higherFirst ? new decimal[] { 90000, 150000 } : new decimal[] { 90000, 120000, 150000 }, rows.Select(e => e.Amount));
            Assert.Equal(rows.Count, rows.Select(e => (e.RetireeID, e.EffectiveDate, e.RankID, e.Amount)).Distinct().Count());
            var higher = sources.Single(s => s.SettlementItemID == higherId);
            var winner = rows.Single(e => e.EntitlementID == higher.FinancialEntitlementID);
            var day = PensionMS.Core.Rules.Entitlements.SettlementExecutionRules.EffectiveFrom(higher.ExecutedAt!.Value);
            Assert.Equal(higherRankId, winner.RankID);
            Assert.Equal(day.ToDateTime(TimeOnly.MinValue), winner.EffectiveDate);
            Assert.Null(winner.EndDate);
            Assert.Equal(winner.EffectiveDate.AddDays(-1), rows[0].EndDate);
            Assert.Equal(winner.EntitlementID, PensionMS.Infrastructure.Services.Pension.Entitlements.FinancialEntitlementQueries.LatestStarted(rows, day)!.EntitlementID);
            successfulIds = sources.Where(s => s.ExecutedAt != null).Select(s => s.SettlementItemID).ToArray();
            Assert.Equal(higherFirst ? 1 : 2, successfulIds.Length);
            Assert.Equal(successfulIds.Length, sources.Where(s => s.ExecutedAt != null).Select(s => s.FinancialEntitlementID).Distinct().Count());
            foreach (var source in sources.Where(s => s.ExecutedAt != null))
            {
                Assert.Equal(scenario.RetireeId, source.RetireeID);
                Assert.Equal(scenario.ActorId, source.ExecutedByUserID);
                Assert.NotNull(source.FinancialEntitlementID);
                Assert.Equal(day, PensionMS.Core.Rules.Entitlements.SettlementExecutionRules.EffectiveFrom(source.ExecutedAt!.Value));
                var effect = rows.Single(e => e.EntitlementID == source.FinancialEntitlementID);
                Assert.Equal(source.ProcessedRankID, effect.RankID);
                Assert.Single(await verify.ImmutableAuditLogs.Where(a => a.Action == "ExecuteSettlementItem" && a.EntityId == source.SettlementItemID).ToListAsync());
                Assert.Single(await verify.ImmutableAuditLogs.Where(a => a.Action == "ApplyFinancialEntitlement" && a.EntityId == effect.EntitlementID).ToListAsync());
            }
            if (higherFirst)
            {
                var lower = sources.Single(s => s.SettlementItemID == scenario.ItemId);
                Assert.Null(lower.ExecutedAt);
                Assert.Null(lower.ExecutedByUserID);
                Assert.Null(lower.FinancialEntitlementID);
                Assert.Null(lower.RetireeID);
                Assert.Equal(pendingLowerVersion, lower.RowVersion);
                Assert.False(await verify.ImmutableAuditLogs.AnyAsync(a => a.Action == "ExecuteSettlementItem" && a.EntityId == lower.SettlementItemID));
                Assert.Equal(firstCounts, await EffectCounts(verify));
                Assert.All(rows, row => Assert.Equal(firstVersions[row.EntitlementID], row.RowVersion));
                Assert.Equal(firstFileVersion, await verify.RetirementFiles.Where(f => f.RetireeID == scenario.RetireeId).Select(f => f.RowVersion).SingleAsync());
            }
            else
            {
                var lower = rows.Single(e => e.RankID == lowerRankId);
                Assert.Equal(winner.EffectiveDate, lower.EffectiveDate);
                Assert.Equal(lower.EffectiveDate, lower.EndDate);
                Assert.True(lower.EntitlementID < winner.EntitlementID);
                Assert.Contains("استبدال", lower.Notes);
            }
            proof = await FinancialProofAsync(scenario.RetireeId);
            foreach (var rank in await verify.Ranks.Where(r => r.RankID == lowerRankId || r.RankID == higherRankId).ToListAsync())
                rank.BaseSalary = 0;
            await verify.SaveChangesAsync();
        }

        int[] counts;
        await using (var db = database.OpenContext()) counts = await EffectCounts(db);
        await using (var db = database.OpenContext(new RejectAnySave()))
        using (var unit = new UnitOfWork(db))
            foreach (var id in successfulIds)
            {
                var replay = await Service(unit, db).ExecuteItemAsync(new()
                    { SettlementItemID = id, RetireeID = scenario.RetireeId }, scenario.ActorId);
                Assert.True(replay.IsSuccess, replay.Message);
            }
        await using var final = database.OpenContext();
        Assert.Equal(counts, await EffectCounts(final));
        Assert.Equal(proof, await FinancialProofAsync(scenario.RetireeId));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HistoricalMissingLink_IsRejected_WhileUnrelatedUnknownRankRemainsUnchanged(bool missingLink)
    {
        var scenario = await SeedAsync("manual");
        int oldId;
        byte[] version;
        await using (var db = database.OpenContext())
        {
            var old = new FinancialEntitlement { RetireeID = scenario.RetireeId, Amount = 123,
                EffectiveDate = new DateTime(1900, 1, 1, 13, 0, 0), Notes = "قديم بلا رتبة" };
            db.Add(old);
            if (missingLink)
            {
                var item = await db.SettlementItems.FindAsync(scenario.ItemId);
                item!.RetireeID = scenario.RetireeId;
                item.ExecutedAt = DateTime.UtcNow;
                item.ExecutedByUserID = scenario.ActorId;
            }
            await db.SaveChangesAsync();
            oldId = old.EntitlementID;
            version = old.RowVersion!;
        }
        await using (var db = database.OpenContext())
        using (var unit = new UnitOfWork(db))
            Assert.Equal(!missingLink, await ApplyAsync(unit, db, scenario, "manual"));
        await using var verify = database.OpenContext();
        var saved = await verify.FinancialEntitlements.FindAsync(oldId);
        Assert.Null(saved!.RankID);
        Assert.Equal(123m, saved.Amount);
        Assert.Equal(version, saved.RowVersion);
        Assert.Equal(missingLink ? 2 : 3, await verify.FinancialEntitlements.CountAsync(e => e.RetireeID == scenario.RetireeId));
        if (missingLink) Assert.Null((await verify.SettlementItems.FindAsync(scenario.ItemId))!.FinancialEntitlementID);
    }

    [Fact]
    public async Task SameDayAutomaticSources_ApplyByOfficialRank_WithoutRequiringCurrentRankChain()
    {
        var scenario = await SeedAsync("individual");
        await using (var db = database.OpenContext())
        {
            var higher = new Rank { RankName = "أعلى " + scenario.Number, RankLevel = 10, BaseSalary = 150000 };
            db.Add(new SettlementItem { Batch = new SettlementsBatch { CreatedByUserID = scenario.ActorId }, MilitaryNumber = scenario.Number,
                CurrentRankID = scenario.OriginalRankId, ProcessedRank = higher });
            await db.SaveChangesAsync();
        }
        await using (var db = database.OpenContext())
        using (var unit = new UnitOfWork(db))
        {
            var response = await Ministry(unit, Service(unit, db)).ProcessItemAsync(scenario.ApprovalId, scenario.ActorId);
            Assert.True(response.IsSuccess, response.Message);
        }
        await using var verify = database.OpenContext();
        var retiree = await verify.Retirees.SingleAsync(r => r.MilitaryNumber == scenario.Number);
        var rows = await verify.FinancialEntitlements.Where(e => e.RetireeID == retiree.RetireeID)
            .OrderBy(e => e.EffectiveDate).ThenBy(e => e.EntitlementID).ToListAsync();
        Assert.Equal(new decimal[] { 90000, 120000, 150000 }, rows.Select(e => e.Amount));
        Assert.Equal(rows[1].EffectiveDate, rows[2].EffectiveDate);
        Assert.Equal(rows[1].EffectiveDate, rows[1].EndDate);
        var selected = PensionMS.Infrastructure.Services.Pension.Entitlements.FinancialEntitlementQueries.SelectForMonth(rows, YemenTime.Today);
        Assert.Equal(150000m, selected!.Amount);
        Assert.Equal(2, await verify.SettlementItems.CountAsync(i => i.RetireeID == retiree.RetireeID && i.FinancialEntitlementID != null));
    }

    [Fact]
    public async Task ConcurrentReferrals_BeforeRetireeExists_NormalizeIdentityAndShareOneRetiree()
    {
        var scenario = await SeedAsync("individual");
        int secondId;
        await using (var db = database.OpenContext())
        {
            var original = await db.MinistryApprovalItems.FindAsync(scenario.ApprovalId);
            original!.MilitaryNumber = ArabicNumber(scenario.Number);
            var second = new MinistryApprovalItem
            {
                MilitaryNumber = scenario.Number, FullName = "إحالة اختبارية أخرى", RankID = scenario.OriginalRankId,
                EnrollmentDate = new(1980, 1, 1), RetirementDate = new(2020, 1, 1),
                Batch = new MinistryApprovalBatch { ImportedByUserID = scenario.ActorId, TotalCount = 1 }
            };
            db.Add(second);
            await db.SaveChangesAsync();
            secondId = second.ApprovalItemID;
        }
        async Task<bool> Run(int id)
        {
            await using var db = database.OpenContext(Audit(scenario.ActorId));
            using var unit = new UnitOfWork(db);
            return (await Ministry(unit, Service(unit, db)).ProcessItemAsync(id, scenario.ActorId)).IsSuccess;
        }
        Assert.All(await Task.WhenAll(Run(scenario.ApprovalId), Run(secondId)), Assert.True);
        await using var verify = database.OpenContext();
        var retiree = Assert.Single(await verify.Retirees.Where(r => r.MilitaryNumber == scenario.Number).ToListAsync());
        Assert.Contains(retiree.ApprovalItemID, new[] { scenario.ApprovalId, secondId });
        Assert.Equal(2, await verify.MinistryApprovalItems.CountAsync(i =>
            (i.ApprovalItemID == scenario.ApprovalId || i.ApprovalItemID == secondId) && i.IsProcessed));
        Assert.Equal(2, await verify.FinancialEntitlements.CountAsync(e => e.RetireeID == retiree.RetireeID));
        Assert.NotNull((await verify.SettlementItems.FindAsync(scenario.ItemId))!.FinancialEntitlementID);
        Assert.False(await verify.RetirementFiles.AnyAsync(f => f.RetireeID == retiree.RetireeID));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HistoricalNormalizedIdentity_IsReusedOrLocallyRejected_WithoutRewritingOldRows(bool ambiguous)
    {
        var scenario = await SeedAsync("individual");
        var other = await SeedAsync("manual");
        byte[] version;
        var historicalNumber = "\u00a0" + ArabicNumber(scenario.Number) + "\t";
        await using (var db = database.OpenContext())
        {
            var row = await db.Retirees.FindAsync(other.RetireeId);
            row!.MilitaryNumber = historicalNumber;
            if (ambiguous)
                db.Add(new Retiree { ApprovalItemID = scenario.ApprovalId, MilitaryNumber = scenario.Number,
                    FullName = "هوية تاريخية مكررة", NationalID = Guid.NewGuid().ToString("N")[..16] });
            await db.SaveChangesAsync();
            version = row.RowVersion!;
        }
        await using (var db = database.OpenContext())
        using (var unit = new UnitOfWork(db))
        {
            var result = await Ministry(unit, Service(unit, db)).ProcessItemAsync(scenario.ApprovalId, scenario.ActorId);
            Assert.Equal(!ambiguous, result.IsSuccess);
            if (ambiguous) Assert.Contains("أكثر من هوية", result.Message);
        }
        await using var verify = database.OpenContext();
        var old = await verify.Retirees.FindAsync(other.RetireeId);
        Assert.Equal(historicalNumber, old!.MilitaryNumber);
        Assert.Equal(version, old.RowVersion);
        Assert.Equal(other.ApprovalId, old.ApprovalItemID);
        var source = await verify.SettlementItems.FindAsync(scenario.ItemId);
        Assert.Equal(ambiguous ? null : (int?)other.RetireeId, source!.RetireeID);
        Assert.Equal(!ambiguous, source.FinancialEntitlementID.HasValue);
        Assert.Equal(!ambiguous, (await verify.MinistryApprovalItems.FindAsync(scenario.ApprovalId))!.IsProcessed);
    }

    [Fact]
    public async Task NewSettlement_AfterFormalEnd_PreservesEndedRowAndCreatesNewEffect()
    {
        var scenario = await SeedAsync("manual");
        int oldId;
        byte[] version;
        string? notes;
        await using (var db = database.OpenContext())
        using (var unit = new UnitOfWork(db))
        {
            var old = await db.FinancialEntitlements.SingleAsync(e => e.RetireeID == scenario.RetireeId);
            oldId = old.EntitlementID;
            var financial = new PensionMS.Infrastructure.Services.Pension.Entitlements.FinancialEntitlementService(
                unit, Notifications(unit), new PensionMS.Infrastructure.Services.Audit.ImmutableAuditService(db), PensionMS.Testing.TestPensionAccess.All(unit));
            Assert.True((await financial.EndAsync(oldId, YemenTime.TodayDateTime.AddDays(-2), scenario.ActorId)).IsSuccess);
            version = old.RowVersion!;
            notes = old.Notes;
        }
        await using (var db = database.OpenContext())
        using (var unit = new UnitOfWork(db))
            Assert.True(await ApplyAsync(unit, db, scenario, "manual"));
        await using var verify = database.OpenContext();
        var ended = await verify.FinancialEntitlements.FindAsync(oldId);
        Assert.Equal(version, ended!.RowVersion);
        Assert.Equal(notes, ended.Notes);
        Assert.Contains("إنهاء رسمي", ended.Notes);
        Assert.Equal(YemenTime.TodayDateTime.AddDays(-2), ended.EndDate);
        Assert.Equal(120000m, (await PensionMS.Infrastructure.Services.Pension.Entitlements.FinancialEntitlementQueries
            .SelectForMonth(verify.FinancialEntitlements.Where(e => e.RetireeID == scenario.RetireeId), YemenTime.Today).SingleAsync()).Amount);
    }

    private static string ArabicNumber(string number) => "\u00a0" + string.Concat(number.Select(c =>
        c is >= '0' and <= '9' ? "٠١٢٣٤٥٦٧٨٩"[c - '0'] : c)) + "\t";

    [Fact]
    public async Task ConcurrentProfileChanges_ToSameNormalizedNumber_OnlyOneCommits()
    {
        var first = await SeedAsync("manual");
        var second = await SeedAsync("manual");
        var target = Guid.NewGuid().ToString("N")[..16];
        async Task<bool> Run(Scenario scenario, string number)
        {
            await using var db = database.OpenContext(Audit(scenario.ActorId));
            using var unit = new UnitOfWork(db);
            var service = new PensionMS.Infrastructure.Services.Pension.Beneficiaries.RetireeService(unit,
                Moq.Mock.Of<PensionMS.Core.Interfaces.IFileStorageService>(), Moq.Mock.Of<PensionMS.Core.Interfaces.IDocumentService>(),
                Moq.Mock.Of<PensionMS.Core.Interfaces.IMissingDocumentService>(),
                Microsoft.Extensions.Logging.Abstractions.NullLogger<PensionMS.Infrastructure.Services.Pension.Beneficiaries.RetireeService>.Instance,
                new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()),
                PensionMS.Testing.TestPensionAccess.All(unit));
            return (await service.UpdateAsync(scenario.RetireeId, new() { MilitaryNumber = number }, scenario.ActorId)).IsSuccess;
        }
        var outcomes = await Task.WhenAll(Run(first, target), Run(second, ArabicNumber(target)));
        Assert.Single(outcomes.Where(success => success));
        Assert.Single(outcomes.Where(success => !success));
        await using var verify = database.OpenContext();
        var retirees = await verify.Retirees.Where(r => r.RetireeID == first.RetireeId || r.RetireeID == second.RetireeId).ToListAsync();
        Assert.Single(retirees.Where(r => r.MilitaryNumber == target));
        Assert.Single(retirees.Where(r => r.MilitaryNumber == first.Number || r.MilitaryNumber == second.Number));
        var files = await verify.RetirementFiles.Where(f => f.RetireeID == first.RetireeId || f.RetireeID == second.RetireeId).ToListAsync();
        Assert.Single(files.Where(f => f.ReviewStatus == FileReviewStatus.PendingReview));
        Assert.Single(files.Where(f => f.ReviewStatus == FileReviewStatus.Approved));
    }

    [Theory]
    [InlineData(0, 120000)]
    [InlineData(1, 0)]
    [InlineData(2, 120000)]
    [InlineData(3, 150000)]
    public async Task MonthlyPayroll_ReadsMonthEndTimeline_WithoutRevivalSnapshotPriceOrWrites(int condition, int expected)
    {
        var scenario = await SeedAsync("manual");
        int fileId;
        Dictionary<int, byte[]> versions;
        await using (var db = database.OpenContext())
        {
            var file = await db.RetirementFiles.SingleAsync(f => f.RetireeID == scenario.RetireeId);
            fileId = file.FileID;
            var state = new PensionMS.Infrastructure.Services.Pension.RetirementFile.ApprovedPensionSnapshot
            {
                Retiree = new Retiree { RetireeID = scenario.RetireeId, FullName = "متقاعد اختباري", IsAlive = true },
                Entitlements = [new FinancialEntitlement { RetireeID = scenario.RetireeId, Amount = 999999 }],
                Books = [new PaymentBook { FileID = fileId, Status = PaymentBookStatus.Active,
                    IssueDate = new(2026, 1, 1), ExpiryDate = new(2026, 12, 31) }],
                Recipients = [new SalaryRecipient { FileID = fileId, RetireeID = scenario.RetireeId,
                    IsActive = true, StartDate = new(2020, 1, 1) }]
            };
            state.MarkReviewed();
            file.LastReviewedFileState = state.Serialize();
            var current = new FinancialEntitlement { RetireeID = scenario.RetireeId, RankID = scenario.OriginalRankId,
                EffectiveDate = new(2026, 6, 20), Amount = 120000,
                EndDate = condition == 0 ? new(2026, 6, 30) : condition == 1 ? new(2026, 6, 29) : null };
            db.Add(current);
            db.Add(new FinancialEntitlement { RetireeID = scenario.RetireeId, RankID = scenario.OriginalRankId,
                EffectiveDate = new(2026, 7, 1), Amount = 200000 });
            await db.SaveChangesAsync();
            if (condition == 3)
            {
                db.Add(new FinancialEntitlement { RetireeID = scenario.RetireeId, RankID = scenario.OriginalRankId,
                    EffectiveDate = current.EffectiveDate, Amount = 150000 });
                await db.SaveChangesAsync();
            }
            file.LastReviewedFileState = state.Serialize();
            await db.SaveChangesAsync();
            versions = await db.FinancialEntitlements.Where(e => e.RetireeID == scenario.RetireeId)
                .ToDictionaryAsync(e => e.EntitlementID, e => e.RowVersion!);
        }
        await using (var db = database.OpenContext(new RejectAnySave()))
        using (var unit = new UnitOfWork(db))
        {
            var result = await new PensionMS.Infrastructure.Services.Payroll.PayrollGenerationService(unit)
                .GenerateForBatchAsync(new SalaryPaymentBatch { BatchMonth = new(2026, 6, 1) }, new(2026, 6, 1), scenario.ActorId);
            var rows = result.GeneratedItems.Where(i => i.FileID == fileId).ToList();
            if (expected == 0)
            {
                Assert.Empty(rows);
                Assert.Contains(result.SkippedItems, i => i.FileNumber == scenario.Number && i.Reason == "لا يوجد استحقاق مالي");
            }
            else Assert.Equal((decimal)expected, Assert.Single(rows).Amount);
            Assert.Empty(db.ChangeTracker.Entries());
        }
        await using var verify = database.OpenContext();
        var persisted = await verify.FinancialEntitlements.Where(e => e.RetireeID == scenario.RetireeId).ToListAsync();
        Assert.Equal(versions.Count, persisted.Count);
        Assert.All(persisted, e => Assert.Equal(versions[e.EntitlementID], e.RowVersion));
    }

    private static async Task<int[]> EffectCounts(PensionMS.Infrastructure.Data.PensionDbContext db) =>
        [await db.AuditLogs.CountAsync(), await db.ImmutableAuditLogs.CountAsync(), await db.FileReviewItems.CountAsync(),
            await db.PensionSuspensions.CountAsync(), await db.Notifications.CountAsync(), await db.Set<NotificationOutbox>().CountAsync()];

    private static AuditSaveChangesInterceptor Audit(int actor)
    {
        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        http.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, actor.ToString())], "اختبار"));
        return new AuditSaveChangesInterceptor(http, new AuditActorContext(new CurrentUserContext(http)));
    }

    private sealed class InjectedSaveFailure : Exception;
    private sealed class RejectAnySave : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default) => throw new InjectedSaveFailure();
    }
    private sealed class FailAtStage(string stage) : SaveChangesInterceptor
    {
        public bool Triggered { get; private set; }
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default)
        {
            var db = eventData.Context!;
            var reached = stage switch
            {
                "financial" => db.ChangeTracker.Entries<FinancialEntitlement>().Any(e => e.Entity.Amount == 120000),
                "execution" => db.ChangeTracker.Entries<SettlementItem>().Any(e => e.Entity.FinancialEntitlementID != null),
                "audit" => db.ChangeTracker.Entries<ImmutableAuditLog>().Any(e => e.Entity.Action == "ExecuteSettlementItem"),
                "outbox" => db.ChangeTracker.Entries<NotificationOutbox>().Any(),
                _ => throw new ArgumentOutOfRangeException(nameof(stage))
            };
            if (reached) { Triggered = true; throw new InjectedSaveFailure(); }
            return new(result);
        }
    }
}
