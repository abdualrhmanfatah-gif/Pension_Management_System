using PensionMS.Core.DTOs.Financial;
using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Pension.Entitlements;

namespace PensionMS.Core.Rules.Entitlements;

/// <summary>قواعد إنشاء الاستحقاقات المالية وتصنيفها والتحقق من ترتيب الرتب.</summary>
public static class PensionEntitlementRules
{
    public sealed record CreationDecision(bool IsAllowed, string? Message, int? PreviousId, DateTime? PreviousEnd);
    public readonly record struct RankDecision(bool IsAllowed, string? Message);
    public readonly record struct ReadState(bool IsActive, string Status);

    /// <summary>يحدد حالة الاستحقاق للشهر المرجعي: وجود سجل فعّال خلال الشهر يعني ساري؛ وإلا تُحدَّد الحالة
    /// من وجود سجل مستقبلي أو أي سجل غير محذوف، أو تكون بلا استحقاق عند عدم وجود سجلات.</summary>
    public static FinancialEntitlementSelectionState EvaluateSelectionState(
        FinancialEntitlement? newestDuringMonth, bool hasUpcoming, bool hasAnyNonDeleted)
    {
        if (newestDuringMonth != null)
            return FinancialEntitlementSelectionState.Active;
        if (hasUpcoming)
            return FinancialEntitlementSelectionState.Future;
        return hasAnyNonDeleted
            ? FinancialEntitlementSelectionState.Ended
            : FinancialEntitlementSelectionState.None;
    }

    /// <summary>يصنف سجل الاستحقاق بالنسبة إلى شهر العرض: المختار ساري، وغير المختار مستقبلي إذا بدأ بعد الشهر،
    /// ومنتهٍ إذا انتهى قبله، ومستبدل في الحالات الأخرى.</summary>
    public static ReadState EvaluateReadState(DateTime effectiveDate, DateTime? endDate,
        bool isSelected, DateOnly onDate)
    {
        var monthStart = new DateOnly(onDate.Year, onDate.Month, 1).ToDateTime(TimeOnly.MinValue);
        var monthEnd = new DateOnly(onDate.Year, onDate.Month, DateTime.DaysInMonth(onDate.Year, onDate.Month))
            .ToDateTime(TimeOnly.MinValue);
        return new(isSelected, isSelected ? "ساري" : effectiveDate.Date > monthEnd ? "مستقبلي" :
            endDate.HasValue && endDate.Value.Date < monthStart ? "منتهٍ" : "مستبدل");
    }

    public static RankDecision EvaluateSettlementRank(int? referenceLevel, int? targetLevel)
    {
        if (referenceLevel is null or <= 0 || targetLevel is null or <= 0)
            return new(false, "ترتيب رتبة المصدر أو الرتبة المرجعية غير صالح");
        return targetLevel < referenceLevel
            ? new(false, "لا يمكن تنفيذ تسوية تخفض الرتبة المستحقة الحالية")
            : new(true, null);
    }

    public static CreationDecision EvaluateCreation(int retireeId, int? rankId, decimal amount, DateOnly start,
        IReadOnlyCollection<FinancialEntitlement> history)
    {
        if (rankId is null or <= 0) return new(false, "رتبة مصدر الاستحقاق غير مثبتة", null, null);
        if (amount <= 0) return new(false, "راتب رتبة الاستحقاق يجب أن يكون أكبر من صفر", null, null);
        var day = start.ToDateTime(TimeOnly.MinValue);
        var matches = history.Where(e => e.RetireeID == retireeId && e.EffectiveDate.Date == day && e.Amount == amount).ToList();
        if (matches.Any(e => e.RankID == null))
            return new(false, "تعذر إثبات عدم التعارض: رتبة استحقاق تاريخي بنفس اليوم والمبلغ مجهولة", null, null);
        if (matches.Any(e => e.RankID == rankId))
            return new(false, "يوجد استحقاق مطابق للمتقاعد واليوم والرتبة والمبلغ من عملية أخرى", null, null);
        var previous = history.Where(e => !e.IsDeleted && e.RetireeID == retireeId && e.EffectiveDate.Date <= day)
            .OrderByDescending(e => e.EffectiveDate.Date).ThenByDescending(e => e.EntitlementID).FirstOrDefault();
        return new(true, null, previous?.EntitlementID,
            previous == null ? null : previous.EffectiveDate.Date == day ? day : day.AddDays(-1));
    }

}
