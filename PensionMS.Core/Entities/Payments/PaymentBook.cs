using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Lookups;
using PensionMS.Core.Entities.Pension.Files;
using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Payments;

/// <summary>
/// دفاتر صرف المعاش
/// </summary>
public class PaymentBook : AuditableEntity
{
    public int PaymentBookID { get; set; }

    public int FileID { get; set; }
    public virtual RetirementFile RetirementFile { get; set; } = null!;

    public string BookNumber { get; set; } = string.Empty;
    public DateOnly IssueDate { get; set; }
    public DateOnly ExpiryDate { get; set; }

    /// <summary>
    /// فعال | منتهي | ملغي | مفقود | تالف
    /// </summary>
    public string Status { get; set; } = "فعال";

    /// <summary>
    /// إلكتروني (بطاقة) | يدوي (دفتر قديم)
    /// </summary>
    public string BookType { get; set; } = "إلكتروني";

    /// <summary>
    /// لون الدفتر اليدوي القديم (أبيض | أخضر | أزرق)
    /// </summary>
    public string? LegacyColor { get; set; }

    /// <summary>
    /// تجديد سنوي | تغيير وكيل | تعيين وكيل | تعديل وصي | تعديل مستحقين | بدل فاقد | بدل تالف | إصدار أول
    /// </summary>
    public string? ChangeReason { get; set; }

    public string? RecipientName { get; set; }

    /// <summary>
    /// متقاعد | وكيل | وصي | مستحق
    /// </summary>
    public string? RecipientType { get; set; }

    public string? Notes { get; set; }

    /// <summary>
    /// الفرع الذي أصدر دفتر الصرف
    /// </summary>
    public int? IssuingBranchID { get; set; }
    public virtual PensionFundBranch? IssuingBranch { get; set; }

    public int PendingReviewStatus { get; set; } = 0;

    public virtual User? CreatedByUser { get; set; }

    public virtual User? UpdatedByUser { get; set; }

    public virtual ICollection<SalaryPaymentItem> SalaryPaymentItems { get; set; } = new List<SalaryPaymentItem>();
}
