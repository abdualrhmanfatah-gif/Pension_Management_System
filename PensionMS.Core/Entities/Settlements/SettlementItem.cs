using PensionMS.Core.Entities;
using PensionMS.Core.Interfaces;
using PensionMS.Core.Entities.Lookups;
using PensionMS.Core.Entities.Pension.Beneficiaries;
using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Settlements;

/// <summary>
/// تفاصيل التسويات
/// </summary>
public class SettlementItem : AuditableEntity
{
    public int SettlementItemID { get; set; }

    public int BatchID { get; set; }
    public virtual SettlementsBatch Batch { get; set; } = null!;

    public int? ApprovalItemID { get; set; }
    public virtual MinistryApprovalItem? ApprovalItem { get; set; }

    public string? MilitaryNumber { get; set; }


    public string? FullName { get; set; }

    public int? RetireeID { get; set; }
    public virtual Retiree? Retiree { get; set; }

    public int? DecisionID { get; set; }
    public virtual SettlementDecision? Decision { get; set; }

    public int CurrentRankID { get; set; }
    public virtual Rank CurrentRank { get; set; } = null!;

    public int ProcessedRankID { get; set; }
    public virtual Rank ProcessedRank { get; set; } = null!;

    public decimal Amount { get; set; }
    public decimal? Deductions { get; set; }
    public decimal NetAmount => Amount - (Deductions ?? 0);

    public int SerialNumber { get; set; }
    public string? Notes { get; set; }

    public DateTime? ExecutedAt { get; set; }
    public int? FinancialEntitlementID { get; set; }
    public int? ExecutedByUserID { get; set; }
    public virtual User? ExecutedByUser { get; set; }

    public virtual User? CreatedByUser { get; set; }

    public virtual User? UpdatedByUser { get; set; }

    public byte[]? RowVersion { get; set; }
}
