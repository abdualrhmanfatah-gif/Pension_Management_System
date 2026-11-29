using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Documents;
using PensionMS.Core.Entities.Pension.Files;
using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Pension.Entitlements;

/// <summary>
/// إيقاف المعاش
/// </summary>
public class PensionSuspension : AuditableEntity
{
    public int SuspensionID { get; set; }

    public int FileID { get; set; }
    public virtual RetirementFile RetirementFile { get; set; } = null!;

    public virtual User? CreatedByUser { get; set; }

    public int? EndedByUserID { get; set; }
    public virtual User? EndedByUser { get; set; }

    public virtual User? UpdatedByUser { get; set; }

    public DateTime SuspensionDate { get; set; }
    public string SuspensionReason { get; set; } = string.Empty;
    public string SuspensionSource { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTime? EndDate { get; set; }
    public string? EndReason { get; set; }

    public byte[]? RowVersion { get; set; }

    public virtual ICollection<DocumentPledge> DocumentPledges { get; set; } = new List<DocumentPledge>();
    public virtual ICollection<Document> Documents { get; set; } = new List<Document>();
}
