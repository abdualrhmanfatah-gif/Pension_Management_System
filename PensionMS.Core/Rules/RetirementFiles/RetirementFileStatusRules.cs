using PensionMS.Core.Constants;
using PensionMS.Core.DTOs.Financial;
using PensionMS.Core.Entities;

namespace PensionMS.Core.Rules.RetirementFiles;

/// <summary>سياسة تحولات حالات ملف التقاعد؛ تحميل حقائق الاستحقاق يبقى خارج Core.</summary>
public static class RetirementFileStatusRules
{
    public static IReadOnlySet<int> GetAllowedTransitions(int currentStatus, FileReviewStatus reviewStatus,
        FinancialEntitlementSelectionState? financialState = null)
    {
        if (reviewStatus == FileReviewStatus.PendingReview)
            return new HashSet<int>();

        if (currentStatus == FileStatusConstants.New)
            return new HashSet<int> { FileStatusConstants.Pending };

        if (currentStatus == FileStatusConstants.Active && reviewStatus == FileReviewStatus.Approved &&
            financialState == FinancialEntitlementSelectionState.Ended)
            return new HashSet<int> { FileStatusConstants.EntitlementEnded };

        return new HashSet<int>();
    }

    public static bool CanTransition(int currentStatus, int targetStatus, FileReviewStatus reviewStatus,
        FinancialEntitlementSelectionState? financialState = null) =>
        GetAllowedTransitions(currentStatus, reviewStatus, financialState).Contains(targetStatus);
}
