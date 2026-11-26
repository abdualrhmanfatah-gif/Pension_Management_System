using PensionMS.Core.Constants;
using PensionMS.Core.DTOs.Financial;
using PensionMS.Core.Entities;
using PensionMS.Core.Rules.RetirementFiles;

namespace PensionMS.Tests.Rules;

public class RetirementFileStatusRulesTests
{
    [Theory]
    [InlineData(FileStatusConstants.New, FileReviewStatus.None, null, FileStatusConstants.Pending)]
    [InlineData(FileStatusConstants.New, FileReviewStatus.PendingReview, null, 0)]
    [InlineData(FileStatusConstants.Active, FileReviewStatus.Approved, FinancialEntitlementSelectionState.Ended, FileStatusConstants.EntitlementEnded)]
    [InlineData(FileStatusConstants.Active, FileReviewStatus.Approved, FinancialEntitlementSelectionState.Active, 0)]
    [InlineData(FileStatusConstants.Active, FileReviewStatus.None, FinancialEntitlementSelectionState.Ended, 0)]
    [InlineData(FileStatusConstants.EntitlementEnded, FileReviewStatus.Approved, FinancialEntitlementSelectionState.Ended, 0)]
    public void AllowedTransitions_RequireExecutableReviewAndEntitlementFacts(int currentStatus,
        FileReviewStatus reviewStatus, FinancialEntitlementSelectionState? financialState, int expectedStatus)
    {
        var allowed = RetirementFileStatusRules.GetAllowedTransitions(currentStatus, reviewStatus, financialState);

        Assert.Equal(expectedStatus == 0 ? 0 : 1, allowed.Count);
        if (expectedStatus != 0) Assert.Contains(expectedStatus, allowed);
    }

    [Theory]
    [InlineData(FileStatusConstants.New, false, true)]
    [InlineData(FileStatusConstants.Active, false, true)]
    [InlineData(FileStatusConstants.EntitlementEnded, false, true)]
    [InlineData(FileStatusConstants.Pending, false, true)]
    [InlineData(3, false, false)]
    [InlineData(FileStatusConstants.Active, true, false)]
    public void IsEditable_PreservesCurrentStatusPolicy(int status, bool deleted, bool expected)
    {
        var file = new RetirementFile { StatusID = status, IsDeleted = deleted };

        Assert.Equal(expected, RetirementFileActivationRules.IsEditable(file));
    }
}
