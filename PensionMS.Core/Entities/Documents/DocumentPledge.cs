using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Pension.Entitlements;
using PensionMS.Core.Entities.Pension.Files;
using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Documents;

/// <summary>
/// التعهدات بإحضار الوثائق
/// </summary>
public class DocumentPledge : AuditableEntity
{
    public int PledgeID { get; set; }

    public int FileID { get; set; }
    public virtual RetirementFile RetirementFile { get; set; } = null!;

    public int? SuspensionID { get; set; }
    public virtual PensionSuspension? Suspension { get; set; }

    public virtual User? CreatedByUser { get; set; }

    public virtual User? UpdatedByUser { get; set; }

    public int? ExtendedByUserID { get; set; }
    public virtual User? ExtendedByUser { get; set; }

    public string? PledgeNumber { get; set; }
    public DateTime PledgeDate { get; set; }
    public DateTime Deadline { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? Reason { get; set; }
    public DateTime? FulfilledAt { get; set; }
    public string PledgedByType { get; set; } = string.Empty;
    public string? PledgedByName { get; set; }
    public DateTime? OriginalDeadline { get; set; }
    public bool IsExtended { get; set; }
    public DateTime? ExtendedAt { get; set; }
    public string? ExtensionReason { get; set; }

    public byte[]? RowVersion { get; set; }

    public virtual ICollection<MissingDocument> MissingDocuments { get; set; } = new List<MissingDocument>();
    public virtual ICollection<Document> Documents { get; set; } = new List<Document>();
}
