using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using PensionMS.Core.DTOs.Financial;
using PensionMS.Core.Entities;
using PensionMS.Core.Interfaces;
using PensionMS.Core.Time;
using PensionMS.Infrastructure.Services.Pension.Entitlements;
using PensionMS.Testing;

namespace PensionMS.Tests.Services;

public class FinancialEntitlementTimelineTests
{
    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(10000001)]
    public async Task Opening_UsesRankSalaryAndReferralDate_NotApprovalSalary(int? ignoredSalary)
    {
        var f = new Fixture();
        f.Retiree.ApprovalItem.Salary = ignoredSalary;
        f.Ranks[0].BaseSalary = 10000001m;
        var result = await f.OpenAsync();
        Assert.True(result.IsSuccess, result.Message);
        var row = Assert.Single(f.Rows);
        Assert.Equal(10000001m, row.Amount);
        Assert.Equal(1, row.RankID);
        Assert.Equal(new DateTime(2020, 1, 1), row.EffectiveDate);
    }

    [Theory]
    [InlineData("unprocessed")]
    [InlineData("rank")]
    [InlineData("date")]
    [InlineData("salary")]
    public async Task MissingBaselineFacts_FailWithoutSaving(string reason)
    {
        var f = new Fixture();
        if (reason == "unprocessed") f.Retiree.ApprovalItem.IsProcessed = false;
        if (reason == "rank") f.Retiree.ApprovalItem.RankID = null;
        if (reason == "date") f.Retiree.ApprovalItem.RetirementDate = null;
        if (reason == "salary") f.Ranks[0].BaseSalary = 0;
        Assert.False((await f.OpenAsync()).IsSuccess);
        f.Unit.Verify(u => u.SaveChangesAsync(), Times.Never);
    }

    [Fact]
    public async Task Settlement_CreatesBaselineAndItsOwnDayEffect_WithoutRequiringFile()
    {
        var f = new Fixture();
        f.Files.Clear();
        f.Settlements.Add(f.Settlement());
        var result = await f.ApplyAsync();
        Assert.True(result.IsSuccess, result.Message);
        Assert.False(result.Data!.IsReplay);
        Assert.Equal(new[] { 90000m, 120000m }, f.Rows.Select(e => e.Amount));
        Assert.Equal(new DateTime(2026, 6, 3), f.Rows[0].EndDate);
        Assert.Equal(new DateTime(2026, 6, 4), result.Data.Entitlement.EffectiveDate);
        Assert.Equal(3, result.Data.Entitlement.RankID);
        f.Unit.Verify(u => u.CommitAsync(), Times.Never);
    }

    [Fact]
    public async Task Replay_UsesStoredIdentityAndMoney_BeforeCurrentPricing_AndDoesNotReopen()
    {
        var f = new Fixture();
        var source = f.Settlement();
        source.ExecutedAt = Fixture.AppliedAt;
        source.ExecutedByUserID = 7;
        source.FinancialEntitlementID = 15;
        f.Settlements.Add(source);
        f.Rows.Add(new FinancialEntitlement { EntitlementID = 15, RetireeID = 2, RankID = 3,
            Amount = 110000, EffectiveDate = new DateTime(2026, 6, 4), EndDate = new DateTime(2026, 6, 5) });
        f.Ranks[1].BaseSalary = 0;
        var result = await f.ApplyAsync();
        Assert.True(result.IsSuccess, result.Message);
        Assert.True(result.Data!.IsReplay);
        Assert.Equal(15, result.Data.Entitlement.EntitlementID);
        Assert.Equal(110000, result.Data.Entitlement.Amount);
        Assert.Equal(new DateTime(2026, 6, 5), result.Data.Entitlement.EndDate);
        f.Unit.Verify(u => u.SaveChangesAsync(), Times.Never);
        Assert.Empty(f.Audit.Invocations);
    }

    [Fact]
    public async Task LegacyExecutionWithoutLink_IsNotReconstructed()
    {
        var f = new Fixture();
        var source = f.Settlement();
        source.ExecutedAt = Fixture.AppliedAt;
        f.Settlements.Add(source);
        Assert.False((await f.ApplyAsync()).IsSuccess);
        Assert.Empty(f.Rows);
        f.Unit.Verify(u => u.SaveChangesAsync(), Times.Never);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InconsistentHistoricalExecutionDate_RejectsDependentOpeningOrSettlement(bool opening)
    {
        var f = new Fixture();
        f.Rows.Add(new FinancialEntitlement { EntitlementID = 8, RetireeID = 2, RankID = 1,
            Amount = 90000, EffectiveDate = new DateTime(2026, 6, 3) });
        f.Settlements.Add(new SettlementItem { SettlementItemID = 4, RetireeID = 2,
            MilitaryNumber = f.Retiree.MilitaryNumber, ProcessedRankID = 1,
            ExecutedAt = Fixture.AppliedAt, ExecutedByUserID = 7, FinancialEntitlementID = 8 });
        if (!opening) f.Settlements.Add(f.Settlement());

        var result = opening ? (await f.OpenAsync()).IsSuccess : (await f.ApplyAsync()).IsSuccess;

        Assert.False(result);
        Assert.Single(f.Rows);
        f.Unit.Verify(u => u.SaveChangesAsync(), Times.Never);
        Assert.Empty(f.Audit.Invocations);
    }

    [Fact]
    public async Task DifferentSourceWithSameKey_FailsWithoutBorrowingExistingRow()
    {
        var f = new Fixture();
        f.Settlements.Add(f.Settlement());
        f.Rows.Add(new FinancialEntitlement { EntitlementID = 8, RetireeID = 2, RankID = 3,
            Amount = 120000, EffectiveDate = new DateTime(2026, 6, 4) });
        var result = await f.ApplyAsync();
        Assert.False(result.IsSuccess);
        Assert.Contains("مطابق", result.Message!);
        Assert.Single(f.Rows);
        f.Unit.Verify(u => u.SaveChangesAsync(), Times.Never);
    }

    [Fact]
    public async Task UnrelatedLegacyUnknownRank_DoesNotBlockKnownCurrentSource()
    {
        var f = new Fixture();
        f.Settlements.Add(f.Settlement());
        f.Rows.Add(new FinancialEntitlement { EntitlementID = 1, RetireeID = 2, Amount = 123,
            EffectiveDate = new DateTime(2000, 1, 1), EndDate = new DateTime(2001, 1, 1) });
        f.Rows.Add(new FinancialEntitlement { EntitlementID = 2, RetireeID = 2, RankID = 1, Amount = 90000,
            EffectiveDate = new DateTime(2020, 1, 1) });
        Assert.True((await f.ApplyAsync()).IsSuccess);
        Assert.Null(f.Rows[0].RankID);
        Assert.Equal(123, f.Rows[0].Amount);
        Assert.Equal(new DateTime(2001, 1, 1), f.Rows[0].EndDate);
    }

    [Fact]
    public async Task UnknownReferenceRank_BlocksOnlyDependentApplication()
    {
        var f = new Fixture();
        f.Settlements.Add(f.Settlement());
        f.Rows.Add(new FinancialEntitlement { EntitlementID = 8, RetireeID = 2, Amount = 120000,
            EffectiveDate = new DateTime(2026, 6, 4) });
        Assert.False((await f.ApplyAsync()).IsSuccess);
        f.Unit.Verify(u => u.SaveChangesAsync(), Times.Never);
        Assert.Null(f.Rows[0].RankID);
    }

    [Fact]
    public async Task AfterFormalEnd_NewSettlementDoesNotChangeEndedRow()
    {
        var f = new Fixture();
        f.Settlements.Add(f.Settlement());
        f.Rows.Add(new FinancialEntitlement { EntitlementID = 8, RetireeID = 2, RankID = 1, Amount = 90000,
            EffectiveDate = new DateTime(2020, 1, 1), EndDate = new DateTime(2025, 1, 1), Notes = "إنهاء رسمي" });
        Assert.True((await f.ApplyAsync()).IsSuccess);
        Assert.Equal(new DateTime(2025, 1, 1), f.Rows[0].EndDate);
        Assert.Equal("إنهاء رسمي", f.Rows[0].Notes);
        Assert.Equal(2, f.Rows.Count);
    }

    [Fact]
    public async Task OpeningRejectsPendingSettlement_WithoutExecutingIt()
    {
        var f = new Fixture();
        f.Settlements.Add(f.Settlement());
        var result = await f.OpenAsync();
        Assert.False(result.IsSuccess);
        Assert.Contains("معلقة", result.Message!);
        Assert.Empty(f.Rows);
        Assert.Null(f.Settlements[0].ExecutedAt);
        f.Unit.Verify(u => u.SaveChangesAsync(), Times.Never);
    }

    [Fact]
    public async Task ReadsDoNotInventPensionOrReviveSupersededHistory()
    {
        var f = new Fixture();
        Assert.Empty((await f.Service.GetByRetireeIdAsync(2)).Data!);
        Assert.Equal(FinancialEntitlementSelectionState.None,
            (await f.Service.GetActiveByRetireeIdAsync(2, YemenTime.Today)).Data!.State);
        f.Rows.Add(new FinancialEntitlement { EntitlementID = 1, RetireeID = 2, Amount = 10, EffectiveDate = new DateTime(2000, 1, 1), EndDate = new DateTime(2002, 1, 1) });
        f.Rows.Add(new FinancialEntitlement { EntitlementID = 2, RetireeID = 2, Amount = 20,
            EffectiveDate = new DateTime(2001, 1, 1), EndDate = new DateTime(2002, 1, 1) });
        Assert.Equal(FinancialEntitlementSelectionState.Ended,
            (await f.Service.GetActiveByRetireeIdAsync(2, YemenTime.Today)).Data!.State);
        Assert.All((await f.Service.GetByRetireeIdAsync(2)).Data!, dto => Assert.False(dto.IsActive));
        f.Unit.Verify(u => u.SaveChangesAsync(), Times.Never);
    }

    [Fact]
    public async Task WriterRequiresTransaction_AndPropagatesSaveFailureToItsOwner()
    {
        var f = new Fixture();
        f.Unit.Setup(u => u.HasActiveTransaction).Returns(false);
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.OpenAsync());
        f.Unit.Setup(u => u.HasActiveTransaction).Returns(true);
        f.Unit.Setup(u => u.SaveChangesAsync()).ThrowsAsync(new IOException("فشل الحفظ"));
        await Assert.ThrowsAsync<IOException>(() => f.OpenAsync());
        f.Unit.Verify(u => u.BeginTransactionAsync(), Times.Never);
        f.Unit.Verify(u => u.CommitAsync(), Times.Never);
        f.Unit.Verify(u => u.RollbackAsync(), Times.Never);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReadsAgreeOnSavedRankMoneyAndState_WithoutRevivingPrevious(bool ended)
    {
        var f = new Fixture();
        var ms = new DateOnly(PensionMS.Core.Time.YemenTime.Today.Year, PensionMS.Core.Time.YemenTime.Today.Month, 1);
        f.Retiree.FullName = "متقاعد قراءة";
        f.Ranks[1].RankName = "رتبة الأثر";
        f.Ranks[1].BaseSalary = 999999;
        f.Rows.AddRange([
            new() { EntitlementID = 1, RetireeID = 2, Retiree = f.Retiree, Amount = 17,
                EffectiveDate = ms.AddMonths(-2).ToDateTime(TimeOnly.MinValue), EndDate = ms.AddDays(-1).ToDateTime(TimeOnly.MinValue) },
            new() { EntitlementID = 2, RetireeID = 2, Retiree = f.Retiree, RankID = 1, Rank = f.Ranks[0], Amount = 90,
                EffectiveDate = ms.ToDateTime(TimeOnly.MinValue), EndDate = ms.AddMonths(1).AddDays(-1).ToDateTime(TimeOnly.MinValue) },
            new() { EntitlementID = 3, RetireeID = 2, Retiree = f.Retiree, RankID = 3, Rank = f.Ranks[1], Amount = 120,
                EffectiveDate = ms.ToDateTime(TimeOnly.MinValue),
                EndDate = ended ? ms.AddDays(-1).ToDateTime(TimeOnly.MinValue) : ms.AddMonths(1).AddDays(-1).ToDateTime(TimeOnly.MinValue) },
            new() { EntitlementID = 4, RetireeID = 2, Retiree = f.Retiree, RankID = 3, Rank = f.Ranks[1], Amount = 140,
                EffectiveDate = ms.AddMonths(1).ToDateTime(TimeOnly.MinValue) },
            new() { EntitlementID = 5, RetireeID = 2, Retiree = f.Retiree, Amount = 999,
                EffectiveDate = PensionMS.Core.Time.YemenTime.TodayDateTime, IsDeleted = true }
        ]);
        var agents = new Mock<IRepository<Agent>>();
        agents.Setup(r => r.Query()).Returns(new TestAsyncEnumerable<Agent>(Array.Empty<Agent>()));
        f.Unit.Setup(u => u.Agents).Returns(agents.Object);
        var history = (await f.Service.GetByRetireeIdAsync(2)).Data!;
        var search = (await f.Service.SearchAsync(f.Retiree.FullName)).Data!;
        Assert.Equal(new[] { 4, 3, 2, 1 }, history.Select(e => e.EntitlementID));
        foreach (var row in history)
        {
            var detail = (await f.Service.GetByIdAsync(row.EntitlementID)).Data!;
            var found = search.Single(e => e.EntitlementID == row.EntitlementID);
            Assert.Equal((row.Amount, row.RankID, row.RankName, row.IsActive, row.Status),
                (detail.Amount, detail.RankID, detail.RankName, detail.IsActive, detail.Status));
            Assert.Equal((row.Amount, row.RankID, row.RankName, row.IsActive, row.Status),
                (found.Amount, found.RankID, found.RankName, found.IsActive, found.Status));
        }
        Assert.Equal("مستقبلي", history.Single(e => e.EntitlementID == 4).Status);
        Assert.Equal(120, history.Single(e => e.EntitlementID == 3).Amount);
        Assert.Equal("رتبة الأثر", history.Single(e => e.EntitlementID == 3).RankName);
        Assert.Null(history.Single(e => e.EntitlementID == 1).RankID);
        Assert.Null(history.Single(e => e.EntitlementID == 1).RankName);
        var active = (await f.Service.GetActiveByRetireeIdAsync(2, YemenTime.Today)).Data!.Entitlement;
        if (ended)
        {
            // سجل r3 انتهى قبل الشهر؛ الشهر يدفع أجدد سجل فعّال فيه (r2) ولا تُعاد حياة r3.
            Assert.Equal(2, active!.EntitlementID);
            Assert.Equal("ساري", active.Status);
            Assert.Single(history.Where(e => e.IsActive));
            Assert.Equal("منتهٍ", history.Single(e => e.EntitlementID == 3).Status);
        }
        else
        {
            Assert.Equal(3, active!.EntitlementID);
            Assert.Equal("ساري", active.Status);
            Assert.Single(history.Where(e => e.IsActive));
        }
        f.Unit.Verify(u => u.SaveChangesAsync(), Times.Never);
        Assert.Empty(f.Audit.Invocations);
    }

    private sealed class Fixture
    {
        public static DateTime AppliedAt => new(2026, 6, 3, 21, 0, 0, DateTimeKind.Utc);
        public List<Rank> Ranks { get; } = [new() { RankID = 1, BaseSalary = 90000, RankLevel = 1 }, new() { RankID = 3, BaseSalary = 120000, RankLevel = 2 }];
        public Mock<IUnitOfWork> Unit { get; } = new();
        public Mock<IImmutableAuditService> Audit { get; } = new();
        public List<FinancialEntitlement> Rows { get; } = [];
        public List<SettlementItem> Settlements { get; } = [];
        public List<RetirementFile> Files { get; } = [];
        public Retiree Retiree { get; } = new() { RetireeID = 2, ApprovalItemID = 11, MilitaryNumber = "4000585",
            ApprovalItem = new MinistryApprovalItem { ApprovalItemID = 11, IsProcessed = true,
                Salary = 90000, RankID = 1, EnrollmentDate = new DateOnly(1980, 1, 1),
                RetirementDate = new DateOnly(2020, 1, 1) } };
        public FinancialEntitlementService Service { get; }
        public Fixture()
        {
            Files.Add(new RetirementFile { FileID = 1, RetireeID = 2, StatusID = PensionMS.Core.Constants.FileStatusConstants.New,
                FileOpenDate = new DateTime(2026, 6, 4, 8, 0, 0, DateTimeKind.Utc) });
            Unit.Setup(u => u.HasActiveTransaction).Returns(true);
            var retirees = Repo(new List<Retiree> { Retiree });
            var financial = Repo(Rows);
            financial.Setup(r => r.AddAsync(It.IsAny<FinancialEntitlement>())).Callback<FinancialEntitlement>(row =>
                { row.EntitlementID = Rows.Select(e => e.EntitlementID).DefaultIfEmpty(0).Max() + 1; Rows.Add(row); }).Returns(Task.CompletedTask);
            Unit.Setup(u => u.Retirees).Returns(retirees.Object);
            Unit.Setup(u => u.FinancialEntitlements).Returns(financial.Object);
            Unit.Setup(u => u.SettlementItems).Returns(Repo(Settlements).Object);
            Unit.Setup(u => u.RetirementFiles).Returns(Repo(Files).Object);
            Unit.Setup(u => u.Ranks).Returns(Repo(Ranks).Object);
            Unit.Setup(u => u.AuditLogs).Returns(Repo(new List<AuditLog>()).Object);
            Unit.Setup(u => u.SaveChangesAsync()).ReturnsAsync(1);
            Service = new FinancialEntitlementService(Unit.Object, Mock.Of<INotificationService>(), Audit.Object,
                TestPensionAccess.All(Unit.Object));
        }
        public Task<Core.DTOs.Common.ApiResponse<FinancialEntitlementDto>> OpenAsync() => Service.CreateForFileAsync(1, 7);
        public Task<Core.DTOs.Common.ApiResponse<SettlementEntitlementResult>> ApplyAsync() => Service.ApplySettlementAsync(3, 2, 7, AppliedAt);
        public SettlementItem Settlement() => new() { SettlementItemID = 3, RetireeID = 2, MilitaryNumber = Retiree.MilitaryNumber,
            ProcessedRankID = 3, ProcessedRank = Ranks[1],
            Decision = new SettlementDecision { DecisionNumber = "42", DecisionDate = new DateTime(2026, 1, 1) } };
        private static Mock<IRepository<T>> Repo<T>(List<T> rows) where T : class
        {
            var result = new Mock<IRepository<T>>();
            result.Setup(r => r.Query()).Returns(() => new TestAsyncEnumerable<T>(rows));
            return result;
        }
    }
}
