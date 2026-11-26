using Microsoft.EntityFrameworkCore;
using PensionMS.Core.Entities;
using PensionMS.Core.DTOs.Financial;
using PensionMS.Core.Rules.Entitlements;
using PensionMS.Infrastructure.Data;
using PensionMS.Infrastructure.Services.Pension.Entitlements;

namespace PensionMS.Tests.Services;

public class FinancialEntitlementDecisionTests
{
    private static readonly DateOnly Day = new(2026, 11, 4);
    private static FinancialEntitlement Row(int id, decimal amount = 100, int? rank = 2, bool deleted = false) =>
        new() { EntitlementID = id, RetireeID = 1, Amount = amount, RankID = rank, IsDeleted = deleted,
            EffectiveDate = Day.ToDateTime(TimeOnly.MinValue) };

    [Theory]
    [InlineData(null, 8, false)]
    [InlineData(8, null, false)]
    [InlineData(0, 8, false)]
    [InlineData(8, -1, false)]
    [InlineData(8, 7, false)]
    [InlineData(8, 8, true)]
    [InlineData(8, 9, true)]
    public void RankDecision_UsesOfficialLevel_WithoutInventingASourceChain(int? reference, int? target, bool allowed) =>
        Assert.Equal(allowed, PensionEntitlementRules.EvaluateSettlementRank(reference, target).IsAllowed);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DuplicateKey_IsRejectedAcrossSourcesAndDeletion(bool deleted)
    {
        var existing = Row(10, deleted: deleted);
        Assert.False(PensionEntitlementRules.EvaluateCreation(1, 2, 100, Day, [existing]).IsAllowed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-1)]
    public void NewRankMustBeKnownAndValid(int? rank) =>
        Assert.False(PensionEntitlementRules.EvaluateCreation(1, rank, 100, Day, []).IsAllowed);

    [Theory]
    [InlineData(0)]
    [InlineData(-100)]
    public void NewPriceMustBePositive(int amount) =>
        Assert.False(PensionEntitlementRules.EvaluateCreation(1, 2, amount, Day, []).IsAllowed);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnknownHistoricalRankWithSameDayAndAmount_CannotProveNoConflict(bool deleted)
    {
        var existing = Row(10, rank: null, deleted: deleted);
        existing.EffectiveDate = existing.EffectiveDate.AddHours(17);
        Assert.False(PensionEntitlementRules.EvaluateCreation(1, 2, 100, Day, [existing]).IsAllowed);
        Assert.True(PensionEntitlementRules.EvaluateCreation(1, 2, 200, Day, [existing]).IsAllowed);
        Assert.True(PensionEntitlementRules.EvaluateCreation(1, 2, 100, Day.AddDays(1), [existing]).IsAllowed);
        Assert.Null(existing.RankID);
        Assert.Equal(17, existing.EffectiveDate.Hour);
    }

    [Fact]
    public void SameDay_DifferentRankOrAmount_AreRetainedInPersistedSequence()
    {
        var first = Row(10);
        var second = Row(11, rank: 3);
        var third = Row(12, 200, 3);
        Assert.True(PensionEntitlementRules.EvaluateCreation(1, 3, 100, Day, [first]).IsAllowed);
        var decision = PensionEntitlementRules.EvaluateCreation(1, 3, 200, Day, [first, second]);
        Assert.True(decision.IsAllowed);
        Assert.Equal(second.EntitlementID, decision.PreviousId);
        Assert.Equal(Day.ToDateTime(TimeOnly.MinValue), decision.PreviousEnd);
        Assert.Same(third, FinancialEntitlementQueries.SelectForMonth(new[] { third, first, second }, Day));
    }

    [Fact]
    public void SqlSelection_PicksNewestRowEffectiveDuringMonthWindow()
    {
        using var db = new PensionDbContext(new DbContextOptionsBuilder<PensionDbContext>()
            .UseSqlServer("Server=unused;Database=unused;Trusted_Connection=True;TrustServerCertificate=True").Options);
        var sql = FinancialEntitlementQueries.SelectForMonth(db.FinancialEntitlements, Day).ToQueryString();
        Assert.Contains("NOT EXISTS", sql);
        Assert.Contains("[EntitlementID] >", sql);
        Assert.Contains("CONVERT(date", sql);
    }

    [Fact]
    public void NewestRowEffectiveDuringMonthWins_EvenWhenEndedInsideIt()
    {
        var older = Row(1);
        older.EffectiveDate = Day.AddYears(-2).ToDateTime(TimeOnly.MinValue);
        var newer = Row(2);
        newer.EffectiveDate = Day.AddDays(-10).ToDateTime(TimeOnly.MinValue);
        newer.EndDate = Day.AddDays(-1).ToDateTime(TimeOnly.MinValue);

        // سريان داخل الشهر يبقى مصروفاً؛ السجل المفتوح الأقدم لا يحل بديلاً عنه.
        Assert.Same(newer, FinancialEntitlementQueries.SelectForMonth([older, newer], Day));
        Assert.Equal(FinancialEntitlementSelectionState.Active,
            PensionEntitlementRules.EvaluateSelectionState(newer, false, true));
    }

    [Fact]
    public void EndedBeforeMonthAndUpcomingStart_StayDistinctWithoutAnySelectedRow()
    {
        var future = Row(2);
        future.EffectiveDate = Day.AddMonths(1).ToDateTime(TimeOnly.MinValue);
        var deleted = Row(3, deleted: true);

        Assert.Null(FinancialEntitlementQueries.SelectForMonth([future], Day));
        Assert.Equal(FinancialEntitlementSelectionState.Future,
            PensionEntitlementRules.EvaluateSelectionState(null, true, true));
        Assert.Null(FinancialEntitlementQueries.SelectForMonth([deleted], Day));
        Assert.Equal(FinancialEntitlementSelectionState.None,
            PensionEntitlementRules.EvaluateSelectionState(null, false, false));
        Assert.Null(FinancialEntitlementQueries.LatestStarted([future], Day));
    }

    [Theory]
    [InlineData(1, null, false, "مستبدل")]      // فعّال داخل الشهر دون أن يكون الأجدد
    [InlineData(27, null, false, "مستقبلي")]    // يبدأ بعد نهاية الشهر
    [InlineData(-5, -5, false, "منتهٍ")]        // انتهى قبل بداية الشهر
    [InlineData(-5, 5, false, "مستبدل")]
    [InlineData(0, 0, false, "مستبدل")]
    [InlineData(-2, 2, true, "ساري")]
    public void ReadState_UsesExplicitMonthWindowAndSelectedEffect(int startOffset, int? endOffset,
        bool selected, string expected)
    {
        var state = PensionEntitlementRules.EvaluateReadState(Day.AddDays(startOffset).ToDateTime(TimeOnly.MinValue),
            endOffset.HasValue ? Day.AddDays(endOffset.Value).ToDateTime(TimeOnly.MinValue) : null, selected, Day);
        Assert.Equal(selected, state.IsActive);
        Assert.Equal(expected, state.Status);
    }
}
