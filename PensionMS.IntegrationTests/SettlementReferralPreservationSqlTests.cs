using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using OfficeOpenXml;
using PensionMS.Core.Constants;
using PensionMS.Core.DTOs.Common;
using PensionMS.Core.DTOs.Settlements;
using PensionMS.Core.Entities;
using PensionMS.Core.Interfaces;
using PensionMS.Core.Interfaces.Accounting;
using PensionMS.Core.Rules.Entitlements;
using PensionMS.Infrastructure.Data;
using PensionMS.Infrastructure.Reporting.Exporters;
using PensionMS.Infrastructure.Repositories;
using PensionMS.Infrastructure.Services.Audit;
using PensionMS.Infrastructure.Services.Pension.Entitlements;
using PensionMS.Infrastructure.Services.Pension.MinistryApproval;
using PensionMS.Infrastructure.Services.Settlements;
using PensionMS.Testing;

namespace PensionMS.IntegrationTests;

public partial class SettlementReferralPreservationSqlTests(SqlTestDatabase database) : IClassFixture<SqlTestDatabase>
{
    [Theory]
    [InlineData("manual")]
    [InlineData("import")]
    [InlineData("upload")]
    [InlineData("individual")]
    [InlineData("bulk")]
    public async Task EveryEntry_ExecutesOnce_PreservesReferralAndCreatesLinkedFinancialEffect(string entry)
    {
        var scenario = await SeedAsync(entry);
        await using (var db = database.OpenContext())
        using (var unit = new UnitOfWork(db))
            Assert.True(await ApplyAsync(unit, db, scenario, entry));
        await using var verify = database.OpenContext();
        var retiree = await verify.Retirees.SingleAsync(r => r.MilitaryNumber == scenario.Number);
        var item = Assert.Single(await verify.SettlementItems.Where(i => i.MilitaryNumber == scenario.Number).ToListAsync());
        Assert.Equal(retiree.RetireeID, item.RetireeID);
        Assert.Equal(retiree.ApprovalItemID, item.ApprovalItemID);
        Assert.NotNull(item.ExecutedAt);
        Assert.Equal(scenario.ActorId, item.ExecutedByUserID);
        Assert.Equal(scenario.Number, item.MilitaryNumber);
        var from = SettlementExecutionRules.EffectiveFrom(item.ExecutedAt.Value);
        Assert.Equal(PensionMS.Core.Time.YemenTime.Today, from);
        Assert.NotNull(item.FinancialEntitlementID);
        var approval = await verify.MinistryApprovalItems.SingleAsync(a => a.ApprovalItemID == scenario.ApprovalId);
        Assert.Equal(scenario.OriginalRankId, approval.RankID);
        Assert.Equal(90000m, approval.Salary);
        Assert.Single(await verify.ImmutableAuditLogs.Where(a => a.EntityType == nameof(SettlementItem) && a.EntityId == item.SettlementItemID).ToListAsync());
        var file = await verify.RetirementFiles.SingleOrDefaultAsync(f => f.RetireeID == retiree.RetireeID);
        if (file != null)
        {
            Assert.Equal(FileStatusConstants.Pending, file.StatusID);
            Assert.Equal(FileReviewStatus.PendingReview, file.ReviewStatus);
            Assert.True(await verify.FileReviewItems.AnyAsync(r => r.RetirementFileID == file.FileID));
            Assert.True(await verify.PensionSuspensions.AnyAsync(h => h.FileID == file.FileID));
        }
        var periods = await verify.FinancialEntitlements.Where(e => e.RetireeID == retiree.RetireeID).ToListAsync();
        Assert.Equal(2, periods.Count);
        var effect = Assert.Single(periods.Where(e => e.EntitlementID == item.FinancialEntitlementID));
        Assert.Equal(120000m, effect.Amount);
        Assert.Equal(item.ProcessedRankID, effect.RankID);
        Assert.Equal(from.ToDateTime(TimeOnly.MinValue), effect.EffectiveDate);
        var baseline = Assert.Single(periods.Where(e => e.EntitlementID != effect.EntitlementID));
        Assert.Equal(90000m, baseline.Amount);
        Assert.Equal(effect.EffectiveDate.AddDays(-1), baseline.EndDate);
        if (scenario.RetireeId != 0)
        {
            Assert.Equal(scenario.OriginalRankId, (await verify.RetirementFiles.SingleAsync(f => f.RetireeID == retiree.RetireeID)).RankID);
        }
    }

    [Theory]
    [InlineData("manual")]
    [InlineData("import")]
    [InlineData("upload")]
    [InlineData("individual")]
    [InlineData("bulk")]
    public async Task FailureAfterExecutionSave_RollsBackOwnerOperation_AndRetrySucceeds(string entry)
    {
        var scenario = await SeedAsync(entry);
        var failure = new FailAfterExecutionSave();
        await using (var db = database.OpenContext(failure))
        using (var unit = new UnitOfWork(db))
        {
            var success = false;
            try { success = await ApplyAsync(unit, db, scenario, entry); }
            catch (InvalidOperationException) { }
            Assert.False(success);
            Assert.True(failure.Triggered);
        }
        await using (var verify = database.OpenContext())
        {
            var items = await verify.SettlementItems.IgnoreQueryFilters().Where(i => i.MilitaryNumber == scenario.Number).ToListAsync();
            if (entry is "import" or "upload") Assert.Empty(items);
            else Assert.Null(Assert.Single(items).ExecutedAt);
            if (entry == "upload") Assert.False(await verify.SettlementsBatches.IgnoreQueryFilters()
                .AnyAsync(b => b.BatchNumber != null && b.BatchNumber.StartsWith(scenario.Number + "-")));
            Assert.False(await verify.ImmutableAuditLogs.AnyAsync(a => a.ActorId == scenario.ActorId));
            if (scenario.RetireeId == 0)
            {
                Assert.False(await verify.Retirees.AnyAsync(r => r.MilitaryNumber == scenario.Number));
                Assert.False((await verify.MinistryApprovalItems.FindAsync(scenario.ApprovalId))!.IsProcessed);
            }
        }
        await using var retryDb = database.OpenContext();
        using var retryUnit = new UnitOfWork(retryDb);
        Assert.True(await ApplyAsync(retryUnit, retryDb, scenario, entry));
    }

    [Fact]
    public async Task ConcurrentManualRequests_KeepOneExecutionAndOneAudit()
    {
        var scenario = await SeedAsync("manual");
        async Task<bool> Run()
        {
            await using var db = database.OpenContext();
            using var unit = new UnitOfWork(db);
            return await ApplyAsync(unit, db, scenario, "manual");
        }
        Assert.All(await Task.WhenAll(Run(), Run()), result => Assert.True(result));
        await using var verify = database.OpenContext();
        var item = await verify.SettlementItems.FindAsync(scenario.ItemId);
        Assert.NotNull(item!.ExecutedAt);
        Assert.Single(await verify.ImmutableAuditLogs.Where(a => a.EntityType == nameof(SettlementItem) && a.EntityId == scenario.ItemId).ToListAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReferralPermission_IsSufficientForAutomaticExecution_ButNotManual(bool bulk)
    {
        var scenario = await SeedAsync(bulk ? "bulk" : "individual");
        await using var db = database.OpenContext();
        using var unit = new UnitOfWork(db);
        var access = new Mock<IAccessiblePensionRepository>();
        var query = await TestPensionAccess.All(unit).ForCurrentOperationAsync();
        access.Setup(a => a.ForCurrentOperationAsync()).ReturnsAsync(query);
        access.Setup(a => a.ForPermissionAsync("Ministry.Manage")).ReturnsAsync(query);
        access.Setup(a => a.ForPermissionAsync("Settlement.Manage"))
            .ThrowsAsync(new PensionMS.Core.Exceptions.BranchScopeAccessException());
        var service = Service(unit, db, access.Object);
        var ministry = Ministry(unit, service);
        if (bulk) Assert.True((await ministry.ProcessBulkApprovalsAsync(new() { scenario.ApprovalId }, scenario.ActorId)).IsSuccess);
        else Assert.True((await ministry.ProcessItemAsync(scenario.ApprovalId, scenario.ActorId)).IsSuccess);
        var retiree = await db.Retirees.SingleAsync(r => r.MilitaryNumber == scenario.Number);
        await Assert.ThrowsAsync<PensionMS.Core.Exceptions.BranchScopeAccessException>(() => service.ExecuteItemAsync(
            new() { SettlementItemID = scenario.ItemId, RetireeID = retiree.RetireeID }, scenario.ActorId));
        access.Verify(a => a.ForPermissionAsync("Ministry.Manage"), Times.Exactly(2));
    }

    [Fact]
    public async Task OuterTransaction_RollbackRemovesExecutionAndAudit()
    {
        var scenario = await SeedAsync("manual");
        await using (var db = database.OpenContext())
        using (var unit = new UnitOfWork(db))
        {
            await unit.BeginTransactionAsync();
            Assert.True(await ApplyAsync(unit, db, scenario, "manual"));
            Assert.True(unit.HasActiveTransaction);
            await unit.RollbackAsync();
        }
        await using var verify = database.OpenContext();
        Assert.Null((await verify.SettlementItems.FindAsync(scenario.ItemId))!.ExecutedAt);
        Assert.False(await verify.ImmutableAuditLogs.AnyAsync(a => a.ActorId == scenario.ActorId));
    }

    private static SettlementService Service(IUnitOfWork unit, PensionDbContext db, IAccessiblePensionRepository? access = null)
    {
        access ??= TestPensionAccess.All(unit);
        var audit = new ImmutableAuditService(db);
        var notifications = Notifications(unit);
        var financial = new FinancialEntitlementService(unit, notifications, audit, access);
        return new(unit, new SettlementRepository(db), financial, notifications,
            Mock.Of<IJournalEntryService>(), audit, new MemoryCache(new MemoryCacheOptions()),
            Mock.Of<IMissingDocumentService>(), new ExcelReportExporter(new ExcelReportTemplate()), access);
    }
    private static INotificationService Notifications(IUnitOfWork unit) =>
        new PensionMS.Infrastructure.Services.Notifications.NotificationService(unit,
            Mock.Of<Microsoft.AspNetCore.SignalR.IHubContext<PensionMS.Infrastructure.Services.Notifications.NotificationHub,
                PensionMS.Core.Interfaces.Notifications.INotificationClient>>(),
            Mock.Of<IFileStorageService>(), TestPensionAccess.AllowAllPermissions());

    private static MinistryApprovalService Ministry(IUnitOfWork unit, ISettlementService service) =>
        new(unit, Notifications(unit), new ExcelReportExporter(new ExcelReportTemplate()), new PdfReportExporter(), service, TestPensionAccess.All(unit));

    private static async Task<bool> ApplyAsync(IUnitOfWork unit, PensionDbContext db, Scenario scenario, string entry)
    {
        var service = Service(unit, db);
        if (entry == "individual") return (await Ministry(unit, service).ProcessItemAsync(scenario.ApprovalId, scenario.ActorId)).IsSuccess;
        if (entry == "bulk") return (await Ministry(unit, service).ProcessBulkApprovalsAsync(new() { scenario.ApprovalId }, scenario.ActorId)).IsSuccess;
        if (entry == "manual") return (await service.ExecuteItemAsync(new()
            { SettlementItemID = scenario.ItemId, RetireeID = scenario.RetireeId }, scenario.ActorId)).IsSuccess;
        ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
        using var excel = new ExcelPackage();
        var sheet = excel.Workbook.Worksheets.Add("تسوية اختبارية");
        for (var col = 1; col <= 5; col++) sheet.Cells[1, col].Value = "حقل";
        sheet.Cells[2, 1].Value = 1;
        sheet.Cells[2, 2].Value = scenario.Number;
        sheet.Cells[2, 3].Value = scenario.OriginalRankName;
        sheet.Cells[2, 4].Value = "متقاعد اختباري";
        sheet.Cells[2, 5].Value = scenario.NewRankName;
        var dto = new ImportSettlementExcelDto { File = new ExcelFile(excel.GetAsByteArray()), DecisionNumber = scenario.Number };
        return entry == "upload"
            ? (await service.CreateDecisionWithExcelAsync(dto, scenario.ActorId)).IsSuccess
            : (await service.ImportExcelAsync(scenario.BatchId, dto, scenario.ActorId)).IsSuccess;
    }

    private async Task<Scenario> SeedAsync(string entry)
    {
        await using var db = database.OpenContext();
        var suffix = Guid.NewGuid().ToString("N")[..16];
        var user = new User { Username = suffix, FullName = "مستخدم اختباري", PasswordHash = "test" };
        var original = new Rank { RankName = "أصلية " + suffix, RankLevel = 8, BaseSalary = 90000 };
        var processed = new Rank { RankName = "معالجة " + suffix, RankLevel = 9, BaseSalary = 120000 };
        var automatic = entry is "individual" or "bulk";
        var approval = new MinistryApprovalItem
        {
            FullName = "متقاعد اختباري", MilitaryNumber = suffix, Rank = original, Salary = 90000,
            IsProcessed = !automatic, EnrollmentDate = new(1980, 1, 1), RetirementDate = new(2020, 1, 1),
            Batch = new MinistryApprovalBatch { ImportedByUser = user, TotalCount = 1 }
        };
        var retiree = automatic ? null : new Retiree
            { ApprovalItem = approval, FullName = "متقاعد اختباري", MilitaryNumber = suffix, NationalID = suffix };
        var batch = new SettlementsBatch { BatchNumber = suffix, CreatedByUser = user, Status = BatchStatusConstants.New };
        SettlementItem? item = entry is "import" or "upload" ? null : new()
        {
            Batch = batch, MilitaryNumber = suffix, FullName = "متقاعد اختباري", CurrentRank = original,
            ProcessedRank = processed, CreatedByUser = user
        };
        db.AddRange(approval, processed, batch);
        if (item != null) db.Add(item);
        if (retiree != null)
        {
            db.Add(new RetirementFile { Retiree = retiree, Rank = original, FileNumber = suffix, AssignedEmployee = user,
                PensionBranch = new PensionFundBranch { BranchName = suffix, IsActive = true },
                StatusID = FileStatusConstants.Active, ReviewStatus = FileReviewStatus.Approved });
            db.Add(new FinancialEntitlement { Retiree = retiree, Rank = original, Amount = 90000, EffectiveDate = new(2020, 1, 1) });
        }
        await db.SaveChangesAsync();
        return new(user.UserID, approval.ApprovalItemID, retiree?.RetireeID ?? 0, item?.SettlementItemID ?? 0,
            batch.BatchID, original.RankID, suffix, original.RankName, processed.RankName);
    }
    private sealed record Scenario(int ActorId, int ApprovalId, int RetireeId, int ItemId, int BatchId,
        int OriginalRankId, string Number, string OriginalRankName, string NewRankName);
    private sealed class ExcelFile(byte[] bytes) : IRemoteFile
    {
        public string FileName => "test.xlsx";
        public string ContentType => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
        public long Length => bytes.Length;
        public Stream OpenReadStream() => new MemoryStream(bytes, false);
    }
    private sealed class FailAfterExecutionSave : SaveChangesInterceptor
    {
        private bool _executing;
        public bool Triggered { get; private set; }
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            _executing = eventData.Context!.ChangeTracker.Entries<SettlementItem>()
                .Any(e => e.Property(i => i.ExecutedAt).IsModified && e.Entity.ExecutedAt != null);
            return new(result);
        }
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default)
        {
            if (!_executing) return new(result);
            Triggered = true;
            throw new InvalidOperationException("فشل اختباري بعد حفظ التنفيذ");
        }
    }
}
