using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Lookups;
using PensionMS.Core.Entities.Pension.Beneficiaries;
using PensionMS.Core.Entities.Security;
using PensionMS.Core.Entities.Settlements;

namespace PensionMS.Core.Entities.Pension.Entitlements;

/// <summary>
/// الاستحقاقات المالية
/// </summary>
public class FinancialEntitlement : AuditableEntity
{
    public int EntitlementID { get; set; }

    public int RetireeID { get; set; }
    public virtual Retiree Retiree { get; set; } = null!;

    public int? BatchID { get; set; }
    public virtual SettlementsBatch? Batch { get; set; }

    public decimal Amount { get; set; }
    public int? RankID { get; set; }
    public virtual Rank? Rank { get; set; }
    public DateTime EffectiveDate { get; set; }
    public DateTime? EndDate { get; set; }
    public string? Notes { get; set; }

    public virtual User? CreatedByUser { get; set; }

    public virtual User? UpdatedByUser { get; set; }

    public byte[]? RowVersion { get; set; }
}
