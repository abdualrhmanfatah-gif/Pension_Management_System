using PensionMS.Core.Entities;
using PensionMS.Core.Interfaces;
using PensionMS.Core.Entities.Documents;
using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Settlements;

/// <summary>
/// كشوفات اعتماد القوة
/// </summary>
public class MinistryApprovalBatch : AuditableEntity
{
    public int BatchID { get; set; }

    public virtual User? CreatedByUser { get; set; }
    public virtual User? UpdatedByUser { get; set; }

    public int ImportedByUserID { get; set; }
    public virtual User ImportedByUser { get; set; } = null!;

    public string? BatchNumber { get; set; }
    public DateTime BatchDate { get; set; }
    public DateTime ReceivedDate { get; set; }
    public int TotalCount { get; set; }
    public int ProcessedCount { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? Notes { get; set; }

    public virtual ICollection<MinistryApprovalItem> MinistryApprovalItems { get; set; } = new List<MinistryApprovalItem>();
    public virtual ICollection<Document> Documents { get; set; } = new List<Document>();
}
