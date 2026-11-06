using System.Linq.Expressions;
using PensionMS.Core.Entities;

namespace PensionMS.Core.Rules.Entitlements;

/// <summary>تواريخ الاستحقاق تقويمية؛ يوم البداية والنهاية مشمولان في السريان.</summary>
public static class PensionEntitlementRules
{
    public sealed record CreationDecision(bool IsAllowed, string? Message, int? PreviousId, DateTime? PreviousEnd);
    public readonly record struct RankDecision(bool IsAllowed, string? Message);
    public readonly record struct ReadState(bool IsActive, string Status);

    public static ReadState EvaluateReadState(DateTime effectiveDate, DateTime? endDate,
        bool isSelected, DateOnly onDate)
    {
        var day = onDate.ToDateTime(TimeOnly.MinValue);
        return new(isSelected, isSelected ? "ساري" : effectiveDate.Date > day ? "مستقبلي" :
            endDate.HasValue && endDate.Value.Date < day ? "منتهٍ" : "مستبدل");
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

    // Choose the latest start first, then examine its end. Filtering out ended rows
    // before choosing could revive a pension superseded by an ended successor.
    public static FinancialEntitlement? LatestStarted(IEnumerable<FinancialEntitlement> rows, DateOnly onDate) =>
        rows.Where(e => !e.IsDeleted && e.EffectiveDate.Date <= onDate.ToDateTime(TimeOnly.MinValue))
            .OrderByDescending(e => e.EffectiveDate.Date).ThenByDescending(e => e.EntitlementID).FirstOrDefault();

    public static FinancialEntitlement? SelectOn(IEnumerable<FinancialEntitlement> rows, DateOnly onDate)
    {
        var row = LatestStarted(rows, onDate);
        return row?.EndDate is { } end && end.Date < onDate.ToDateTime(TimeOnly.MinValue) ? null : row;
    }

    public static IQueryable<FinancialEntitlement> SelectOn(IQueryable<FinancialEntitlement> rows, DateOnly onDate)
    {
        var day = onDate.ToDateTime(TimeOnly.MinValue);
        var started = rows.Where(e => !e.IsDeleted && e.EffectiveDate.Date <= day);
        return started.Where(e => !started.Any(next => next.RetireeID == e.RetireeID &&
            (next.EffectiveDate.Date > e.EffectiveDate.Date || next.EffectiveDate.Date == e.EffectiveDate.Date && next.EntitlementID > e.EntitlementID)))
            .Where(e => e.EndDate == null || e.EndDate.Value.Date >= day);
    }

    public static Expression<Func<FinancialEntitlement, bool>> EffectiveOn(DateOnly onDate) =>
        EffectiveDuring(onDate, onDate);

    public static Expression<Func<FinancialEntitlement, bool>> EffectiveDuring(DateOnly fromDate, DateOnly throughDate)
    {
        var from = fromDate.ToDateTime(TimeOnly.MinValue);
        var through = throughDate.ToDateTime(TimeOnly.MinValue);
        return e => !e.IsDeleted && e.EffectiveDate.Date <= through &&
            (!e.EndDate.HasValue || e.EndDate.Value.Date >= from);
    }

    public static Expression<Func<FinancialEntitlement, bool>> NotEndedOn(DateOnly onDate)
    {
        var day = onDate.ToDateTime(TimeOnly.MinValue);
        return e => !e.IsDeleted && (!e.EndDate.HasValue || e.EndDate.Value.Date >= day);
    }

    public static bool AllEnded(IEnumerable<FinancialEntitlement> entitlements, DateOnly onDate)
    {
        var current = entitlements.Where(e => !e.IsDeleted).ToList();
        var latest = current.OrderByDescending(e => e.EffectiveDate.Date).ThenByDescending(e => e.EntitlementID).FirstOrDefault();
        return latest?.EndDate is { } end && end.Date < onDate.ToDateTime(TimeOnly.MinValue);
    }
}
