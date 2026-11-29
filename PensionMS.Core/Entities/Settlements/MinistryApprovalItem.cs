using PensionMS.Core.Entities;
using PensionMS.Core.Interfaces;
using PensionMS.Core.Entities.Lookups;
using PensionMS.Core.Entities.Pension.Beneficiaries;
using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Settlements;

/// <summary>
/// تفاصيل كشف الإحالة إلى التقاعد (القوة)
/// </summary>
public class MinistryApprovalItem : AuditableEntity
{
    public int ApprovalItemID { get; set; }

    public int BatchID { get; set; }
    public virtual MinistryApprovalBatch Batch { get; set; } = null!;

    public int? RankID { get; set; }
    public virtual Rank? Rank { get; set; }

    public virtual Retiree? Retiree { get; set; }

    public int? ProcessedByUserID { get; set; }
    public virtual User? ProcessedByUser { get; set; }

    public virtual User? CreatedByUser { get; set; }
    public virtual User? UpdatedByUser { get; set; }

    public int SerialNumber { get; set; }
    public string MilitaryNumber { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public byte? Gender { get; set; }
    public string? UnitName { get; set; }
    public DateOnly? EnrollmentDate { get; set; }
    public DateOnly? RetirementDate { get; set; }
    public decimal? Salary { get; set; }
    public int? CategoryID { get; set; }
    public virtual RetireeCategory? Category { get; set; }
    public bool IsProcessed { get; set; }
    public DateTime? ProcessedAt { get; set; }
    public string? Notes { get; set; }
    public string? LinkNumber { get; set; }

    public virtual ICollection<SettlementItem> SettlementItems { get; set; } = new List<SettlementItem>();
}
