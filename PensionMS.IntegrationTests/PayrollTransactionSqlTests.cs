using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using PensionMS.Core.Constants;
using PensionMS.Core.DTOs.Notifications;
using PensionMS.Core.DTOs.Salary;
using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Accounting;
using PensionMS.Core.Entities.Financial;
using PensionMS.Core.Entities.Payments;
using PensionMS.Core.DTOs.MissingDocuments;
using PensionMS.Core.Interfaces;
using PensionMS.Core.Interfaces.Accounting;
using PensionMS.Core.Interfaces.Notifications;
using PensionMS.Core.Time;
using PensionMS.Infrastructure.Repositories;
using PensionMS.Infrastructure.Data;
using PensionMS.Infrastructure.Services.Accounting;
using PensionMS.Infrastructure.Services.Audit;
using PensionMS.Infrastructure.Services.Notifications;
using PensionMS.Infrastructure.Services.Payroll;
using PensionMS.Infrastructure.Services.Pension.Entitlements;
using PensionMS.Infrastructure.Services.Pension.RetirementFile;

namespace PensionMS.IntegrationTests;

public class PayrollTransactionSqlTests(SqlTestDatabase database) : IClassFixture<SqlTestDatabase>
{
    private readonly Mock<IHubContext<NotificationHub, INotificationClient>> _hub = new(MockBehavior.Strict);

    private NotificationService Notifications(IUnitOfWork uow) => new(uow, _hub.Object, Mock.Of<IFileStorageService>(), PensionMS.Testing.TestPensionAccess.AllowAllPermissions());

    private SalaryPaymentBatchService Service(IUnitOfWork uow, IPayrollGenerationService? generator = null) =>
        new(uow, generator ?? new PayrollGenerationService(uow), Mock.Of<IWorkflowTaskService>(),
            Notifications(uow), new JournalEntryService(uow),
            NullLogger<SalaryPaymentBatchService>.Instance,
            new PensionMS.Infrastructure.Reporting.Exporters.ExcelReportExporter(
                new PensionMS.Infrastructure.Reporting.Exporters.ExcelReportTemplate()), PensionMS.Testing.TestPensionAccess.All(uow),
            new PensionSuspensionService(uow, Mock.Of<INotificationService>(), PensionMS.Testing.TestPensionAccess.All(uow), Mock.Of<IDocumentPledgeService>()));

    [Fact]
    public async Task Regeneration_ConcurrentRequests_AndFailureAfterSave_PreserveOneCompleteBatch()
    {
        int batchId, actorId, fileId;
        await using (var db = database.OpenContext())
        {
            var role = await db.Set<Role>().FirstOrDefaultAsync(r => r.RoleName == "Manager")
                ?? new Role { RoleName = "Manager" };
            var actor = new User { Username = "payroll-test", FullName = "اختبار الرواتب", PasswordHash = "test", Role = role };
            var retiree = new Retiree { FullName = "متقاعد اختبار", NationalID = "payroll-test",
                ApprovalItem = new MinistryApprovalItem { FullName = "متقاعد اختبار", MilitaryNumber = "300",
                    Batch = new MinistryApprovalBatch { ImportedByUser = actor } } };
            var file = new RetirementFile { FileNumber = "payroll-test", Retiree = retiree,
                PensionBranch = new PensionFundBranch { BranchName = "فرع الرواتب" }, StatusID = FileStatusConstants.Active };
            db.AddRange(file,
                new PaymentBook { RetirementFile = file, BookNumber = "payroll-test", Status = PaymentBookStatus.Active,
                    IssueDate = YemenTime.Today, ExpiryDate = YemenTime.Today.AddYears(1) },
                new SalaryRecipient { RetirementFile = file, Retiree = retiree, RecipientType = "متقاعد", IsActive = true },
                new FinancialEntitlement { Retiree = retiree, Amount = 120,
                    EffectiveDate = new DateTime(YemenTime.Today.Year, YemenTime.Today.Month, 1) },
                // A future start outside the batch month does not displace its saved pension.
                new FinancialEntitlement { Retiree = retiree, Amount = 999,
                    EffectiveDate = new DateTime(YemenTime.Today.Year, YemenTime.Today.Month, 1).AddMonths(1) });
            var batch = new SalaryPaymentBatch { ImportedByUser = actor, Bank = new Bank { BankName = "بنك اختبار" },
                BatchMonth = YemenTime.TodayDateTime, Status = BatchStatusConstants.Draft };
            db.Add(batch);
            await db.SaveChangesAsync();
            file.LastReviewedFileState = (await ApprovedPensionSnapshot.CaptureAsync(db, file.FileID, retiree.RetireeID)).Serialize();
            await db.SaveChangesAsync();
            (batchId, actorId, fileId) = (batch.BatchID, actor.UserID, file.FileID);
        }

        for (var i = 0; i < 2; i++)
        {
            await using var db = database.OpenContext();
            using var uow = new UnitOfWork(db);
            var result = await Service(uow).GenerateItemsAsync(batchId, actorId);
            Assert.True(result.IsSuccess, result.Message);
            Assert.Equal(1, result.Data!.GeneratedCount);
            Assert.Equal(120, result.Data.TotalAmount);
        }
        await AssertState(2);

        await using (var firstDb = database.OpenContext())
        await using (var secondDb = database.OpenContext())
        {
            using var first = new UnitOfWork(firstDb);
            using var second = new UnitOfWork(secondDb);
            var blocker = new BlockingGenerator(new PayrollGenerationService(first));
            var firstRequest = Service(first, blocker).GenerateItemsAsync(batchId, actorId);
            await blocker.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var secondRequest = Service(second).GenerateItemsAsync(batchId, actorId);
            try
            {
                Assert.NotSame(secondRequest, await Task.WhenAny(secondRequest, Task.Delay(250)));
            }
            finally { blocker.Release.TrySetResult(); }
            Assert.All(await Task.WhenAll(firstRequest, secondRequest), r => Assert.True(r.IsSuccess, r.Message));
        }
        await AssertState(4);

        // Simulate a failure after SQL changes were flushed but before commit.
        await using (var db = database.OpenContext(new FailAfterSave()))
        using (var uow = new UnitOfWork(db))
            await Assert.ThrowsAsync<InvalidOperationException>(() => Service(uow).GenerateItemsAsync(batchId, actorId));
        await AssertState(4);

        // A nested caller owns the transaction: the service must not commit it.
        await using (var db = database.OpenContext())
        using (var uow = new UnitOfWork(db))
        {
            await uow.BeginTransactionAsync();
            Assert.True((await Service(uow).GenerateItemsAsync(batchId, actorId)).IsSuccess);
            Assert.True(uow.HasActiveTransaction);
            await uow.RollbackAsync();
        }
        await AssertState(4);
        _hub.VerifyNoOtherCalls();

        async Task AssertState(int generations)
        {
            await using var db = database.OpenContext();
            var item = Assert.Single(await db.Set<SalaryPaymentItem>().Where(i => i.BatchID == batchId).ToListAsync());
            Assert.Equal(120, item.Amount);
            Assert.Equal(actorId, item.CreatedByUserID);
            Assert.Equal(fileId, item.FileID);
            Assert.NotNull(item.PaymentBookID);
            Assert.Equal(generations, await db.Set<SalaryPaymentItem>().IgnoreQueryFilters().CountAsync(i => i.BatchID == batchId));
            var batch = await db.Set<SalaryPaymentBatch>().SingleAsync(b => b.BatchID == batchId);
            Assert.Equal(1, batch.TotalCount);
            Assert.Equal(120, batch.TotalAmount);
            Assert.Equal(generations, await db.Set<Notification>().CountAsync(n => n.RelatedRecordID == batchId && n.UserID == actorId));
            var outbox = await db.Set<NotificationOutbox>().Where(o => o.Notification.RelatedRecordID == batchId &&
                o.Notification.UserID == actorId).ToListAsync();
            Assert.Equal(generations, outbox.Count);
            Assert.All(outbox, o => Assert.Equal(OutboxStatus.Pending, o.Status));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MixedBatch_ExcludesFirstReview_AndRejectsPrematureSavedItems(bool readableEvidence)
    {
        var scenario = await SeedApprovalAsync(firstReview: true, readableEvidence);
        Dictionary<int, string> financialVersions;
        string firstNumber;
        await using (var db = database.OpenContext())
        {
            financialVersions = await FinancialVersionsAsync(db, scenario);
            firstNumber = (await db.RetirementFiles.FindAsync(scenario.FirstFileId))!.FileNumber;
        }
        await using (var db = database.OpenContext())
        using (var unit = new UnitOfWork(db))
        {
            var result = await Service(unit).GenerateItemsAsync(scenario.BatchId, scenario.ActorId);
            Assert.True(result.IsSuccess, result.Message);
            Assert.Equal(1, result.Data!.GeneratedCount);
            Assert.Equal(result.Data.SkippedItems.Count, result.Data.SkippedCount);
            Assert.Equal(1200m, result.Data.TotalAmount);
            Assert.Contains("لم يعتمد الملف", Assert.Single(result.Data.SkippedItems.Where(i => i.FileNumber == firstNumber)).Reason);
        }
        await using (var db = database.OpenContext())
        {
            var first = await db.RetirementFiles.FindAsync(scenario.FirstFileId);
            Assert.Equal(FileReviewStatus.PendingReview, first!.ReviewStatus);
            Assert.Equal(readableEvidence, !string.IsNullOrEmpty(first.LastReviewedFileState));
            Assert.False(await db.SalaryPaymentItems.AnyAsync(i => i.BatchID == scenario.BatchId && i.FileID == scenario.FirstFileId));
            var premature = new SalaryPaymentItem { BatchID = scenario.BatchId, FileID = first.FileID,
                RetireeID = first.RetireeID, RecipientID = await db.SalaryRecipients.Where(r => r.FileID == first.FileID).Select(r => r.RecipientID).SingleAsync(),
                PaymentBookID = await db.PaymentBooks.Where(b => b.FileID == first.FileID).Select(b => b.PaymentBookID).SingleAsync(),
                Amount = 1200, StatusID = TransactionStatusConstants.PendingSend, CreatedByUserID = scenario.ActorId };
            db.Add(premature);
            var batch = await db.SalaryPaymentBatches.FindAsync(scenario.BatchId);
            batch!.TotalCount = 2;
            batch.TotalAmount = 2400;
            await db.SaveChangesAsync();
        }
        await using (var db = database.OpenContext())
        using (var unit = new UnitOfWork(db))
        {
            var rejected = await Service(unit).ApproveAsync(scenario.BatchId, scenario.ActorId);
            Assert.False(rejected.IsSuccess);
            Assert.Contains("أعد توليد", rejected.Message);
            Assert.False(await db.JournalEntries.AnyAsync(e => e.SourceReferenceID == scenario.BatchId));
            Assert.Equal(BatchStatusConstants.Draft, (await db.SalaryPaymentBatches.FindAsync(scenario.BatchId))!.Status);
            var regenerated = await Service(unit).GenerateItemsAsync(scenario.BatchId, scenario.ActorId);
            Assert.True(regenerated.IsSuccess, regenerated.Message);
            Assert.Equal(1, regenerated.Data!.GeneratedCount);
            Assert.Equal(1200m, regenerated.Data.TotalAmount);
        }
        await using var verify = database.OpenContext();
        Assert.Equal(scenario.ApprovedFileId, (await verify.SalaryPaymentItems.SingleAsync(i => i.BatchID == scenario.BatchId)).FileID);
        AssertFinancialVersions(financialVersions, await FinancialVersionsAsync(verify, scenario));
    }

    [Fact]
    public async Task FirstApproval_EnablesGeneration_ThroughExistingReviewWorkflow()
    {
        var scenario = await SeedApprovalAsync(firstReview: true);
        var firstFileId = scenario.FirstFileId ?? throw new InvalidOperationException("تجهيز أول مراجعة مطلوب");
        await using var db = database.OpenContext();
        using var unit = new UnitOfWork(db);
        var before = await Service(unit).GenerateItemsAsync(scenario.BatchId, scenario.ActorId);
        Assert.Equal(1, before.Data!.GeneratedCount);
        var missing = new Mock<IMissingDocumentService>();
        missing.Setup(m => m.GetRequiredPairsAsync(firstFileId))
            .ReturnsAsync(new List<AutoDetectedMissingDocumentDto>());
        var review = new FileReviewService(unit, PensionMS.Testing.TestPensionAccess.All(unit), missing.Object);
        var approved = await review.ApproveReviewAsync(firstFileId, scenario.ActorId);
        Assert.True(approved.IsSuccess, approved.Message);
        var generated = await Service(unit).GenerateItemsAsync(scenario.BatchId, scenario.ActorId);
        Assert.True(generated.IsSuccess, generated.Message);
        Assert.Equal(2, generated.Data!.GeneratedCount);
        Assert.Equal(2400m, generated.Data.TotalAmount);
        var firstNumber = (await db.RetirementFiles.FindAsync(firstFileId))!.FileNumber;
        var approvedNumber = (await db.RetirementFiles.FindAsync(scenario.ApprovedFileId))!.FileNumber;
        Assert.DoesNotContain(generated.Data.SkippedItems, i => i.FileNumber == firstNumber || i.FileNumber == approvedNumber);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChangedFinancialEffect_AfterGeneration_RejectsApprovalWithoutPartialEffects(bool ended)
    {
        var scenario = await SeedApprovalAsync();
        await GenerateAsync(scenario);
        await using (var db = database.OpenContext())
        using (var unit = new UnitOfWork(db))
        {
            var current = await db.FinancialEntitlements.SingleAsync(e => e.RetireeID == scenario.RetireeId);
            if (ended)
            {
                var financial = new FinancialEntitlementService(unit, Notifications(unit),
                    new ImmutableAuditService(db), PensionMS.Testing.TestPensionAccess.All(unit));
                var result = await financial.EndAsync(current.EntitlementID, scenario.Month.AddMonths(1).AddDays(-2), scenario.ActorId);
                Assert.True(result.IsSuccess, result.Message);
            }
            else
            {
                // Persist the changed financial facts; this test exercises the reader and approval,
                // not the separately tested settlement command that produces those facts.
                db.Add(new FinancialEntitlement { RetireeID = scenario.RetireeId, RankID = scenario.RankId,
                    Amount = 2400, EffectiveDate = scenario.Month.AddDays(1) });
                await db.SaveChangesAsync();
            }
        }
        (int Notifications, int Outbox) notifications;
        Dictionary<int, string> versions;
        await using (var db = database.OpenContext())
        {
            notifications = await NotificationCountsAsync(db, scenario);
            versions = await FinancialVersionsAsync(db, scenario);
        }
        await using (var db = database.OpenContext())
        using (var unit = new UnitOfWork(db))
        {
            var result = await Service(unit).ApproveAsync(scenario.BatchId, scenario.ActorId);
            Assert.False(result.IsSuccess);
            Assert.Contains("أعد توليد", result.Message);
        }
        await using var verify = database.OpenContext();
        var batch = await verify.SalaryPaymentBatches.FindAsync(scenario.BatchId);
        Assert.Equal(BatchStatusConstants.Draft, batch!.Status);
        Assert.Null(batch.ApprovedAt);
        Assert.Null(batch.ApprovedByUserID);
        Assert.Equal(1200m, (await verify.SalaryPaymentItems.SingleAsync(i => i.BatchID == scenario.BatchId)).Amount);
        Assert.False(await verify.JournalEntries.AnyAsync(e => e.SourceReferenceID == scenario.BatchId));
        Assert.Equal(notifications, await NotificationCountsAsync(verify, scenario));
        AssertFinancialVersions(versions, await FinancialVersionsAsync(verify, scenario));
    }

    [Fact]
    public async Task ConcurrentApproval_AfterRankPriceChanges_PostsOneBalancedJournalAtSavedAmount()
    {
        var scenario = await SeedApprovalAsync();
        await GenerateAsync(scenario);
        await using (var db = database.OpenContext())
        {
            (await db.Ranks.FindAsync(scenario.RankId))!.BaseSalary = 9000;
            await db.SaveChangesAsync();
        }
        await using (var firstDb = database.OpenContext())
        await using (var secondDb = database.OpenContext())
        using (var first = new UnitOfWork(firstDb))
        using (var second = new UnitOfWork(secondDb))
        {
            var blocker = new BlockingGenerator(new PayrollGenerationService(first));
            var firstRequest = Service(first, blocker).ApproveAsync(scenario.BatchId, scenario.ActorId);
            await blocker.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var secondRequest = Service(second).ApproveAsync(scenario.BatchId, scenario.ActorId);
            try { Assert.NotSame(secondRequest, await Task.WhenAny(secondRequest, Task.Delay(250))); }
            finally { blocker.Release.TrySetResult(); }
            var outcomes = await Task.WhenAll(firstRequest, secondRequest);
            Assert.Single(outcomes.Where(r => r.IsSuccess));
            Assert.Single(outcomes.Where(r => !r.IsSuccess));
        }
        await AssertApprovedAsync(scenario);
    }

    [Theory]
    [InlineData("journal")]
    [InlineData("balances")]
    [InlineData("outbox")]
    public async Task Approval_SaveFailure_RollsBackRealJournalBalancesBatchAndOutbox_ThenRetries(string stage)
    {
        var scenario = await SeedApprovalAsync();
        await GenerateAsync(scenario);
        (int Notifications, int Outbox) notifications;
        (decimal Debit, decimal Credit) balances;
        await using (var db = database.OpenContext())
        {
            notifications = await NotificationCountsAsync(db, scenario);
            balances = await BalanceTotalsAsync(db);
        }
        var failure = new FailApprovalSave(stage);
        await using (var db = database.OpenContext(failure))
        using (var unit = new UnitOfWork(db))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => Service(unit).ApproveAsync(scenario.BatchId, scenario.ActorId));
            Assert.True(failure.Triggered);
            Assert.False(unit.HasActiveTransaction);
        }
        await using (var db = database.OpenContext())
        {
            var batch = await db.SalaryPaymentBatches.FindAsync(scenario.BatchId);
            Assert.Equal(BatchStatusConstants.Draft, batch!.Status);
            Assert.Null(batch.ApprovedAt);
            Assert.Null(batch.ApprovedByUserID);
            Assert.False(await db.JournalEntries.AnyAsync(e => e.SourceReferenceID == scenario.BatchId));
            Assert.Equal(balances, await BalanceTotalsAsync(db));
            Assert.Equal(notifications, await NotificationCountsAsync(db, scenario));
            Assert.Equal(1200m, (await db.SalaryPaymentItems.SingleAsync(i => i.BatchID == scenario.BatchId)).Amount);
        }
        await using (var db = database.OpenContext())
        using (var unit = new UnitOfWork(db))
        {
            var retried = await Service(unit).ApproveAsync(scenario.BatchId, scenario.ActorId);
            Assert.True(retried.IsSuccess, retried.Message);
        }
        await AssertApprovedAsync(scenario);
    }

    [Fact]
    public async Task NestedApproval_DoesNotCommitJournalOrBatchBeforeItsOwner()
    {
        var scenario = await SeedApprovalAsync();
        await GenerateAsync(scenario);
        (int Notifications, int Outbox) notifications;
        (decimal Debit, decimal Credit) balances;
        await using (var db = database.OpenContext())
        {
            notifications = await NotificationCountsAsync(db, scenario);
            balances = await BalanceTotalsAsync(db);
        }
        await using (var db = database.OpenContext())
        using (var unit = new UnitOfWork(db))
        {
            await unit.BeginTransactionAsync();
            var approved = await Service(unit).ApproveAsync(scenario.BatchId, scenario.ActorId);
            Assert.True(approved.IsSuccess, approved.Message);
            Assert.True(unit.HasActiveTransaction);
            Assert.True(await db.JournalEntries.AnyAsync(e => e.SourceReferenceID == scenario.BatchId));
            await unit.RollbackAsync();
        }
        await using var verify = database.OpenContext();
        Assert.Equal(BatchStatusConstants.Draft, (await verify.SalaryPaymentBatches.FindAsync(scenario.BatchId))!.Status);
        Assert.False(await verify.JournalEntries.AnyAsync(e => e.SourceReferenceID == scenario.BatchId));
        Assert.Equal(balances, await BalanceTotalsAsync(verify));
        Assert.Equal(notifications, await NotificationCountsAsync(verify, scenario));
    }

    [Fact]
    public async Task AccountingRejection_KeepsDraftUnchanged_AndRetryAfterCorrectionPostsOnce()
    {
        var scenario = await SeedApprovalAsync();
        await GenerateAsync(scenario);
        (int Notifications, int Outbox) notifications;
        (decimal Debit, decimal Credit) balances;
        await using (var db = database.OpenContext())
        {
            notifications = await NotificationCountsAsync(db, scenario);
            balances = await BalanceTotalsAsync(db);
            (await db.ChartOfAccounts.SingleAsync(a => a.AccountCode == "359")).IsActive = false;
            await db.SaveChangesAsync();
        }
        try
        {
            await using var db = database.OpenContext();
            using var unit = new UnitOfWork(db);
            var result = await Service(unit).ApproveAsync(scenario.BatchId, scenario.ActorId);
            Assert.False(result.IsSuccess);
            Assert.Contains("غير نشط", result.Message);
        }
        finally
        {
            await using var db = database.OpenContext();
            (await db.ChartOfAccounts.SingleAsync(a => a.AccountCode == "359")).IsActive = true;
            await db.SaveChangesAsync();
        }
        await using (var db = database.OpenContext())
        {
            Assert.Equal(BatchStatusConstants.Draft, (await db.SalaryPaymentBatches.FindAsync(scenario.BatchId))!.Status);
            Assert.False(await db.JournalEntries.AnyAsync(e => e.SourceReferenceID == scenario.BatchId));
            Assert.Equal(notifications, await NotificationCountsAsync(db, scenario));
            Assert.Equal(balances, await BalanceTotalsAsync(db));
        }
        await using (var db = database.OpenContext())
        using (var unit = new UnitOfWork(db))
        {
            var retry = await Service(unit).ApproveAsync(scenario.BatchId, scenario.ActorId);
            Assert.True(retry.IsSuccess, retry.Message);
        }
        await AssertApprovedAsync(scenario);
    }

    private async Task<ApprovalScenario> SeedApprovalAsync(bool firstReview = false, bool readableEvidence = false)
    {
        await using var db = database.OpenContext();
        var suffix = Guid.NewGuid().ToString("N")[..16];
        var manager = await db.Roles.FirstOrDefaultAsync(r => r.RoleName == "Manager") ?? new Role { RoleName = "Manager" };
        var accountant = await db.Roles.FirstOrDefaultAsync(r => r.RoleName == "Accountant") ?? new Role { RoleName = "Accountant" };
        var actor = new User { Username = suffix, FullName = "اختبار كشف", PasswordHash = "test", Role = manager };
        db.Add(new User { Username = suffix + "a", FullName = "محاسب اختباري", PasswordHash = "test", Role = accountant });
        var month = new DateTime(YemenTime.Today.Year, YemenTime.Today.Month, 1);
        var rank = new Rank { RankName = suffix, RankLevel = 8, BaseSalary = 1200 };
        var branch = new PensionFundBranch { BranchName = suffix, IsActive = true };
        RetirementFile File(string number, bool initial)
        {
            var retiree = new Retiree { FullName = "متقاعد اختباري", NationalID = number, MilitaryNumber = number,
                ApprovalItem = new MinistryApprovalItem { FullName = "إحالة اختبار", MilitaryNumber = number,
                    Rank = rank, IsProcessed = true, EnrollmentDate = new(1980, 1, 1), RetirementDate = new(2020, 1, 1),
                    Batch = new MinistryApprovalBatch { ImportedByUser = actor } } };
            var file = new RetirementFile { FileNumber = number, Retiree = retiree, AssignedEmployee = actor,
                PensionBranch = branch, StatusID = initial ? FileStatusConstants.Pending : FileStatusConstants.Active,
                PreviousStatusID = initial ? FileStatusConstants.New : null,
                ReviewStatus = initial ? FileReviewStatus.PendingReview : FileReviewStatus.Approved,
                ReviewRequestedAt = initial ? DateTime.UtcNow.AddMinutes(-1) : null };
            db.AddRange(file, new PaymentBook { RetirementFile = file, BookNumber = number,
                Status = PaymentBookStatus.Active, IssueDate = DateOnly.FromDateTime(month), ExpiryDate = DateOnly.FromDateTime(month.AddYears(1)) },
                new SalaryRecipient { RetirementFile = file, Retiree = retiree, RecipientType = "متقاعد", IsActive = true },
                new FinancialEntitlement { Retiree = retiree, Rank = rank, Amount = 1200, EffectiveDate = month });
            return file;
        }
        var approved = File(suffix, false);
        var first = firstReview ? File(suffix + "f", true) : null;
        var batch = new SalaryPaymentBatch { ImportedByUser = actor, BatchMonth = month,
            Bank = new Bank { BankName = suffix }, Status = BatchStatusConstants.Draft };
        db.Add(batch);
        await db.SaveChangesAsync();
        approved.LastReviewedFileState = (await ApprovedPensionSnapshot.CaptureAsync(db, approved.FileID, approved.RetireeID)).Serialize();
        if (first != null)
        {
            if (readableEvidence) first.LastReviewedFileState = (await ApprovedPensionSnapshot.CaptureAsync(db, first.FileID, first.RetireeID)).Serialize();
            db.Add(new FileReviewItem { RetirementFileID = first.FileID, EntityID = first.FileID,
                EntityType = SystemTableConstants.RetirementFiles, SectionName = "أول مراجعة", SectionType = "File",
                FieldName = "إرسال للمراجعة", Status = FileReviewItemStatusConstants.Pending });
        }
        foreach (var code in new[] { "359", AccountingConstants.AccountCodes.Treasury })
        {
            var account = await db.ChartOfAccounts.FirstOrDefaultAsync(a => a.AccountCode == code);
            if (account == null) db.Add(new ChartOfAccount { AccountCode = code, AccountName = "حساب اختبار " + code,
                AccountNature = code == "359" ? "Debit" : "Credit", IsActive = true, IsPostable = true });
        }
        if (!await db.JournalEntryTypes.AnyAsync(t => t.Code == "PEN"))
            db.Add(new JournalEntryType { Code = "PEN", TypeName = "قيد معاش اختباري", TypeNameEn = "Pension test" });
        if (!await db.FiscalPeriods.AnyAsync())
            db.Add(new FiscalPeriod { PeriodName = "فترة اختبار", StartDate = month.AddYears(-1), EndDate = month.AddYears(1),
                FiscalYear = new FiscalYear { YearName = "سنة اختبار", StartDate = month.AddYears(-1), EndDate = month.AddYears(1) } });
        await db.SaveChangesAsync();
        return new(batch.BatchID, actor.UserID, approved.FileID, first?.FileID, approved.RetireeID, rank.RankID, month);
    }

    private async Task GenerateAsync(ApprovalScenario scenario)
    {
        await using var db = database.OpenContext();
        using var unit = new UnitOfWork(db);
        var generated = await Service(unit).GenerateItemsAsync(scenario.BatchId, scenario.ActorId);
        Assert.True(generated.IsSuccess, generated.Message);
        Assert.Equal(1, generated.Data!.GeneratedCount);
        Assert.Equal(1200m, generated.Data.TotalAmount);
    }

    private async Task AssertApprovedAsync(ApprovalScenario scenario)
    {
        await using var db = database.OpenContext();
        var batch = await db.SalaryPaymentBatches.FindAsync(scenario.BatchId);
        Assert.Equal(BatchStatusConstants.Approved, batch!.Status);
        Assert.Equal(1200m, batch.TotalAmount);
        Assert.Equal(scenario.ActorId, batch.ApprovedByUserID);
        var entry = await db.JournalEntries.Include(e => e.Lines).SingleAsync(e => e.SourceReferenceID == scenario.BatchId);
        Assert.Equal(1200m, entry.TotalDebit);
        Assert.Equal(1200m, entry.TotalCredit);
        Assert.Equal(2, entry.Lines.Count);
        Assert.Equal(1200m, entry.Lines.Sum(l => l.Debit));
        Assert.Equal(1200m, entry.Lines.Sum(l => l.Credit));
        Assert.Equal(1200m, (await db.SalaryPaymentItems.SingleAsync(i => i.BatchID == scenario.BatchId)).Amount);
        Assert.True(await db.Set<NotificationOutbox>().AnyAsync(o => o.Notification.ActorID == scenario.ActorId &&
            o.Notification.RelatedRecordID == scenario.BatchId && o.Notification.RelatedTableID == SystemTableConstants.SalaryPaymentBatches &&
            o.Notification.Title == "اعتماد كشف صرف"));
    }

    private static async Task<(int Notifications, int Outbox)> NotificationCountsAsync(PensionDbContext db, ApprovalScenario scenario) =>
        (await db.Notifications.CountAsync(n => n.ActorID == scenario.ActorId && n.RelatedRecordID == scenario.BatchId),
            await db.Set<NotificationOutbox>().CountAsync(o => o.Notification.ActorID == scenario.ActorId &&
                o.Notification.RelatedRecordID == scenario.BatchId));

    private static async Task<(decimal Debit, decimal Credit)> BalanceTotalsAsync(PensionDbContext db) =>
        (await db.AccountBalances.SumAsync(b => b.PeriodDebit), await db.AccountBalances.SumAsync(b => b.PeriodCredit));

    private static Task<Dictionary<int, string>> FinancialVersionsAsync(PensionDbContext db, ApprovalScenario scenario) =>
        db.FinancialEntitlements.AsNoTracking().Where(e => e.RetireeID == scenario.RetireeId ||
            db.RetirementFiles.Any(f => f.FileID == scenario.FirstFileId && f.RetireeID == e.RetireeID))
            .ToDictionaryAsync(e => e.EntitlementID, e => Convert.ToBase64String(e.RowVersion!));

    private static void AssertFinancialVersions(Dictionary<int, string> expected, Dictionary<int, string> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        Assert.All(expected, pair => Assert.Equal(pair.Value, actual[pair.Key]));
    }

    private sealed record ApprovalScenario(int BatchId, int ActorId, int ApprovedFileId, int? FirstFileId, int RetireeId, int RankId, DateTime Month);

    private sealed class FailApprovalSave(string stage) : SaveChangesInterceptor
    {
        public bool Triggered { get; private set; }
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default)
        {
            var db = eventData.Context!;
            var reached = stage switch
            {
                "journal" => db.ChangeTracker.Entries<JournalEntry>().Any(),
                "balances" => db.ChangeTracker.Entries<AccountBalance>().Any(),
                "outbox" => db.ChangeTracker.Entries<NotificationOutbox>().Any(),
                _ => throw new ArgumentOutOfRangeException(nameof(stage))
            };
            if (reached) { Triggered = true; throw new InvalidOperationException("فشل اختباري بعد حفظ الاعتماد"); }
            return new(result);
        }
    }

    private sealed class FailAfterSave : SaveChangesInterceptor
    {
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("فشل اختباري بعد الحفظ");
    }

    private sealed class BlockingGenerator(IPayrollGenerationService inner) : IPayrollGenerationService
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<PayrollGenerationResult> GenerateForBatchAsync(SalaryPaymentBatch batch, DateTime runAt, int userId)
        {
            Entered.TrySetResult();
            await Release.Task.WaitAsync(TimeSpan.FromSeconds(15));
            return await inner.GenerateForBatchAsync(batch, runAt, userId);
        }
    }
}
