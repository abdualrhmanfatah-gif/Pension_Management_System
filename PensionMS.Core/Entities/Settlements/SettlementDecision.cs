using PensionMS.Core.Entities;
using PensionMS.Core.Interfaces;
using PensionMS.Core.Entities.Documents;
using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Settlements;

/// <summary>
/// قرارات التسوية
/// </summary>
public class SettlementDecision : AuditableEntity
{
    public int DecisionID { get; set; }

    public virtual User? CreatedByUser { get; set; }
    public virtual User? UpdatedByUser { get; set; }

    public string DecisionNumber { get; set; } = string.Empty;
    public DateTime DecisionDate { get; set; }
    public string? DecisionType { get; set; }
    public string? Notes { get; set; }

    public virtual ICollection<SettlementItem> SettlementItems { get; set; } = new List<SettlementItem>();
    public virtual ICollection<Document> Documents { get; set; } = new List<Document>();
}
