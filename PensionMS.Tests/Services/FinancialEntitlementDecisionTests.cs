using Microsoft.EntityFrameworkCore;
using PensionMS.Core.Entities;
using PensionMS.Core.Rules.Entitlements;
using PensionMS.Infrastructure.Data;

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
        Assert.Same(third, PensionEntitlementRules.SelectOn(new[] { third, first, second }, Day));
        third.EndDate = third.EffectiveDate;
        Assert.Null(PensionEntitlementRules.SelectOn(new[] { first, second, third }, Day.AddDays(1)));
    }

    [Fact]
    public void SqlSelection_ChoosesLatestBeforeCheckingItsEnd()
    {
        using var db = new PensionDbContext(new DbContextOptionsBuilder<PensionDbContext>()
            .UseSqlServer("Server=unused;Database=unused;Trusted_Connection=True;TrustServerCertificate=True").Options);
        var sql = PensionEntitlementRules.SelectOn(db.FinancialEntitlements, Day).ToQueryString();
        Assert.Contains("NOT EXISTS", sql);
        Assert.Contains("[EntitlementID] >", sql);
        Assert.Contains("CONVERT(date", sql);
    }

    [Theory]
    [InlineData(1, null, false, "مستقبلي")]
    [InlineData(-2, 0, true, "ساري")]
    [InlineData(-2, 2, true, "ساري")]
    [InlineData(0, 0, false, "مستبدل")]
    [InlineData(-2, null, false, "مستبدل")]
    [InlineData(-2, -1, false, "منتهٍ")]
    public void ReadState_UsesExplicitDayAndSelectedEffect(int startOffset, int? endOffset,
        bool selected, string expected)
    {
        var state = PensionEntitlementRules.EvaluateReadState(Day.AddDays(startOffset).ToDateTime(TimeOnly.MinValue),
            endOffset.HasValue ? Day.AddDays(endOffset.Value).ToDateTime(TimeOnly.MinValue) : null, selected, Day);
        Assert.Equal(selected, state.IsActive);
        Assert.Equal(expected, state.Status);
    }
}
