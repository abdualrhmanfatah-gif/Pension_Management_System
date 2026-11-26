using PensionMS.Core.DTOs.Common;
using PensionMS.Core.DTOs.Financial;

namespace PensionMS.Core.Interfaces;

/// <summary>
/// خدمة الاستحقاقات المالية
/// </summary>
public interface IFinancialEntitlementService
{
    /// <summary>يطبق أثر البند أو يعيد أثره المثبت داخل معاملة المنفذ؛ لا يؤكد المعاملة.</summary>
    Task<ApiResponse<SettlementEntitlementResult>> ApplySettlementAsync(int itemId, int retireeId, int userId, DateTime appliedAtUtc);
    /// <summary>
    /// جلب جميع استحقاقات متقاعد
    /// </summary>
    Task<ApiResponse<List<FinancialEntitlementDto>>> GetByRetireeIdAsync(int retireeId);

    /// <summary>
    /// جلب الاستحقاق الساري حالياً
    /// </summary>
    Task<ApiResponse<FinancialEntitlementSelectionDto>> GetActiveByRetireeIdAsync(int retireeId, DateOnly onDate);

    /// <summary>
    /// جلب استحقاق بالمعرف
    /// </summary>
    Task<ApiResponse<FinancialEntitlementDto>> GetByIdAsync(int id);

    /// <summary>يهيئ أساس الملف الجديد أو يستهلك استحقاقه المحفوظ، ويرفض التسويات المعلقة دون تنفيذها؛ المعاملة للمستدعي.</summary>
    Task<ApiResponse<FinancialEntitlementDto>> CreateForFileAsync(int fileId, int userId);

    /// <summary>
    /// إنهاء استحقاق مالي
    /// </summary>
    Task<ApiResponse<bool>> EndAsync(int id, DateTime endDate, int userId);

    /// <summary>
    /// بحث الاستحقاقات المالية (رقم الملف، الرقم العسكري، هاتف المتتقاعد، اسم المتتقاعد، اسم الوكيل)
    /// </summary>
    Task<ApiResponse<List<FinancialEntitlementDto>>> SearchAsync(string query);
}
