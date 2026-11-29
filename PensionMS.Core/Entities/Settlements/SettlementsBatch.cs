using PensionMS.Core.Entities;
using PensionMS.Core.Interfaces;
using PensionMS.Core.Entities.Documents;
using PensionMS.Core.Entities.Pension.Entitlements;
using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Settlements;

/// <summary>
/// كشف التسويات
/// </summary>
public class SettlementsBatch : AuditableEntity
{
    public int BatchID { get; set; }

    public virtual User? CreatedByUser { get; set; }
    public virtual User? UpdatedByUser { get; set; }

    public string? BatchNumber { get; set; }
    public DateTime ReceivedDate { get; set; }
    public int TotalCount { get; set; }
    public int SourceRowsCount { get; set; } // Number of rows in the source file
    public int SkippedCount { get; set; }    // Number of skipped/failed rows
    public string? FailureReportJson { get; set; } // JSON storage for failed rows details
    public decimal TotalAmount { get; set; }
    public string? Description { get; set; }
    public string Status { get; set; } = string.Empty;

    public virtual ICollection<SettlementItem> SettlementItems { get; set; } = new List<SettlementItem>();
    public virtual ICollection<FinancialEntitlement> FinancialEntitlements { get; set; } = new List<FinancialEntitlement>();
    public virtual ICollection<Document> Documents { get; set; } = new List<Document>();
}
