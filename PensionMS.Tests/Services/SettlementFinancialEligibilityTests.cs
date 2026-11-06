using Microsoft.Extensions.Caching.Memory;
using Moq;
using PensionMS.Core.DTOs.Common;
using PensionMS.Core.DTOs.Settlements;
using PensionMS.Core.Entities;
using PensionMS.Core.Interfaces;
using PensionMS.Infrastructure.Services.Settlements;

namespace PensionMS.Tests.Services;

public class SettlementFinancialEligibilityTests
{
    private readonly Mock<IUnitOfWork> _unit = new();
    private readonly Mock<IFinancialEntitlementService> _financial = new();
    private readonly Mock<IImmutableAuditService> _audit = new();
    private readonly SettlementItem _item = new()
    {
        SettlementItemID = 20, MilitaryNumber = "٤٠٠٠٥٨٥", ProcessedRankID = 2,
        ProcessedRank = new Rank { RankID = 2, RankLevel = 9, BaseSalary = 120000 }
    };
    private readonly Retiree _retiree = new()
    {
        RetireeID = 10, MilitaryNumber = "4000585", ApprovalItemID = 11,
        ApprovalItem = new MinistryApprovalItem { ApprovalItemID = 11, IsProcessed = true, RankID = 1 }
    };
    private bool _active;
    public SettlementFinancialEligibilityTests()
    {
        var items = new Mock<IRepository<SettlementItem>>();
        items.Setup(r => r.Query()).Returns(() => new TestAsyncEnumerable<SettlementItem>(new[] { _item }));
        _unit.Setup(u => u.SettlementItems).Returns(items.Object);
        var retirees = new Mock<IRepository<Retiree>>();
        retirees.Setup(r => r.Query()).Returns(() => new TestAsyncEnumerable<Retiree>(new[] { _retiree }));
        _unit.Setup(u => u.Retirees).Returns(retirees.Object);
        var ranks = new Mock<IRepository<Rank>>();
        ranks.Setup(r => r.Query()).Returns(new TestAsyncEnumerable<Rank>(new[] { new Rank { RankID = 1, RankLevel = 8 } }));
        _unit.Setup(u => u.Ranks).Returns(ranks.Object);
        _unit.SetupGet(u => u.HasActiveTransaction).Returns(() => _active);
        _unit.Setup(u => u.BeginTransactionAsync()).Callback(() => _active = true).Returns(Task.CompletedTask);
        _unit.Setup(u => u.CommitAsync()).Callback(() => _active = false).Returns(Task.CompletedTask);
        _unit.Setup(u => u.RollbackAsync()).Callback(() => _active = false).Returns(Task.CompletedTask);
        _unit.Setup(u => u.SaveChangesAsync()).ReturnsAsync(1);
        var files = new Mock<IRepository<RetirementFile>>();
        files.Setup(r => r.Query()).Returns(() => new TestAsyncEnumerable<RetirementFile>(Array.Empty<RetirementFile>()));
        _unit.Setup(u => u.RetirementFiles).Returns(files.Object);
        _financial.Setup(f => f.ApplySettlementAsync(20, 10, 7, It.IsAny<DateTime>()))
            .ReturnsAsync(() => ApiResponse<PensionMS.Core.DTOs.Financial.SettlementEntitlementResult>.Success(new(
                new PensionMS.Core.DTOs.Financial.FinancialEntitlementDto { EntitlementID = 90 }, _item.ExecutedAt.HasValue)));
    }
    private SettlementService Service() => SettlementServiceFactory.Create(_unit, entitlements: _financial, audit: _audit);
    private Task<ApiResponse<bool>> Execute() => Service().ExecuteItemAsync(
        new ExecuteSettlementItemDto { SettlementItemID = 20, RetireeID = 10 }, 7);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("4000586")]
    public async Task DifferentOrAbsentMilitaryNumber_RejectsBeforeAnyWrite(string? number)
    {
        _item.MilitaryNumber = number;
        Assert.False((await Execute()).IsSuccess);
        Assert.Null(_item.RetireeID);
        Assert.Null(_item.ExecutedAt);
        _unit.Verify(u => u.SaveChangesAsync(), Times.Never);
        _financial.Verify(f => f.ApplySettlementAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<DateTime>()), Times.Never);
    }

    [Fact]
    public async Task Execute_PreservesSourceNumber_RecordsActor_AndLinksFinancialEffect()
    {
        var result = await Execute();
        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal("٤٠٠٠٥٨٥", _item.MilitaryNumber);
        Assert.Equal(10, _item.RetireeID);
        Assert.Equal(11, _item.ApprovalItemID);
        Assert.NotNull(_item.ExecutedAt);
        Assert.Equal(DateTimeKind.Utc, _item.ExecutedAt.Value.Kind);
        Assert.Equal(7, _item.ExecutedByUserID);
        Assert.Equal(90, _item.FinancialEntitlementID);
        _financial.Verify(f => f.ApplySettlementAsync(20, 10, 7, It.IsAny<DateTime>()), Times.Once);
        _unit.Verify(u => u.CommitAsync(), Times.Once);
    }

    [Fact]
    public async Task Retry_DoesNotChangeExecutionActorOrTime()
    {
        Assert.True((await Execute()).IsSuccess);
        var executed = _item.ExecutedAt;
        _unit.Invocations.Clear();
        Assert.True((await Execute()).IsSuccess);
        Assert.Equal(executed, _item.ExecutedAt);
        _unit.Verify(u => u.SaveChangesAsync(), Times.Never);
    }

    [Fact]
    public async Task LowerRank_IsRejected()
    {
        _financial.Setup(f => f.ApplySettlementAsync(20, 10, 7, It.IsAny<DateTime>()))
            .ReturnsAsync(ApiResponse<PensionMS.Core.DTOs.Financial.SettlementEntitlementResult>.Fail("لا يمكن تنفيذ تسوية تخفض الرتبة"));
        Assert.False((await Execute()).IsSuccess);
        Assert.Null(_item.ExecutedAt);
        _unit.Verify(u => u.SaveChangesAsync(), Times.Never);
    }

    [Fact]
    public async Task NestedExecution_LeavesTransactionOwnershipToCaller()
    {
        _active = true;
        Assert.True((await Execute()).IsSuccess);
        _unit.Verify(u => u.CommitAsync(), Times.Never);
        _unit.Verify(u => u.RollbackAsync(), Times.Never);
    }
}
