using PensionMS.Core.Entities;
using System.Linq.Expressions;
using PensionMS.Core.Entities.Pension.Entitlements;

namespace PensionMS.Infrastructure.Services.Pension.Entitlements;

/// <summary>
/// اختيار الاستحقاق المالي لفترة الشهر الكاملة: أي سريان خلال أي يوم من الشهر مؤهل،
/// أجدد سجل فعّال (تاريخ سريان ثم معرف أحدث) يدفع الشهر كاملاً حتى لو بدأ أو انتهى داخلها.
/// `LatestStarted` مرجعية تاريخية للقراءة فقط (تسوية/فتح ملف) ولا يُستخدم للصرف.
/// </summary>
public static class FinancialEntitlementQueries
{
    /// <summary>سجلات غير محذوفة فعّالة خلال أي يوم من الفترة: البداية والنهاية مشمولان.</summary>
    public static Expression<Func<FinancialEntitlement, bool>> EffectiveDuring(DateOnly fromDate, DateOnly throughDate)
    {
        var from = fromDate.ToDateTime(TimeOnly.MinValue);
        var through = throughDate.ToDateTime(TimeOnly.MinValue);
        return e => !e.IsDeleted && e.EffectiveDate.Date <= through &&
            (!e.EndDate.HasValue || e.EndDate.Value.Date >= from);
    }

    /// <summary>حدود الشهر التقويمي الكامل للتاريخ المرجعي.</summary>
    public static (DateOnly From, DateOnly Through) MonthOf(DateOnly onDate) => (
        new(onDate.Year, onDate.Month, 1),
        new(onDate.Year, onDate.Month, DateTime.DaysInMonth(onDate.Year, onDate.Month)));

    /// <summary>الاستحقاق الدَفعي لشهر التاريخ المرجعي — استعلام مترجم في SQL لكل المتقاعدين.</summary>
    public static IQueryable<FinancialEntitlement> SelectForMonth(IQueryable<FinancialEntitlement> rows, DateOnly onDate)
    {
        var (from, through) = MonthOf(onDate);
        var candidates = rows.Where(EffectiveDuring(from, through));
        return candidates.Where(e => !candidates.Any(next => next.RetireeID == e.RetireeID &&
            (next.EffectiveDate.Date > e.EffectiveDate.Date ||
             next.EffectiveDate.Date == e.EffectiveDate.Date && next.EntitlementID > e.EntitlementID)));
    }

    /// <summary>اختيار استحقاق الشهر من سجل مُحمّل لمتقاعد واحد.</summary>
    public static FinancialEntitlement? SelectForMonth(IEnumerable<FinancialEntitlement> rows, DateOnly onDate)
    {
        var (from, through) = MonthOf(onDate);
        return rows.Where(EffectiveDuring(from, through).Compile())
            .OrderByDescending(e => e.EffectiveDate.Date).ThenByDescending(e => e.EntitlementID)
            .FirstOrDefault();
    }

    /// <summary>أحدث سجل غير محذوف بدأ في التاريخ المرجعي أو قبله — مرجعية تاريخية (تسوية/فتح ملف).</summary>
    public static FinancialEntitlement? LatestStarted(IEnumerable<FinancialEntitlement> rows, DateOnly onDate) =>
        rows.Where(e => !e.IsDeleted && e.EffectiveDate.Date <= onDate.ToDateTime(TimeOnly.MinValue))
            .OrderByDescending(e => e.EffectiveDate.Date).ThenByDescending(e => e.EntitlementID).FirstOrDefault();
}
