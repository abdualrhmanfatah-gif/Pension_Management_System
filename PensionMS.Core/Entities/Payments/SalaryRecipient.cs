using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Pension.Beneficiaries;
using PensionMS.Core.Entities.Pension.Files;
using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Payments;

/// <summary>
/// مُستلم المعاش
/// </summary>
public class SalaryRecipient : AuditableEntity
{
    public int RecipientID { get; set; }

    public int FileID { get; set; }
    public virtual RetirementFile RetirementFile { get; set; } = null!;

    public int? RetireeID { get; set; }
    public virtual Retiree? Retiree { get; set; }

    public int? AgentID { get; set; }
    public virtual Agent? Agent { get; set; }

    public int? EntitledID { get; set; }
    public virtual EntitledPerson? EntitledPerson { get; set; }

    public int? GuardianID { get; set; }
    public virtual Guardian? Guardian { get; set; }

    public string RecipientType { get; set; } = string.Empty;
    public DateTime StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }

    // ─── الحصص ─────────────────────────────────────────────
    /// <summary>
    /// النسبة المئوية المحسوبة (من المبلغ المُدخل أو يدوياً)
    /// تُحسب: (المبلغ المُدخل ÷ إجمالي المعاش) × 100
    /// </summary>
    public decimal? SharePercent { get; set; }

    public PendingReviewStatus PendingReviewStatus { get; set; } = PendingReviewStatus.None;

    public virtual User? CreatedByUser { get; set; }

    public virtual User? UpdatedByUser { get; set; }

    public virtual User? DeletedByUser { get; set; }

    public virtual ICollection<SalaryPaymentItem> SalaryPaymentItems { get; set; } = new List<SalaryPaymentItem>();
}
