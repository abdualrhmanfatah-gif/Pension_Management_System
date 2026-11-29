using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Pension.Beneficiaries;
using PensionMS.Core.Entities.Pension.Files;
using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Documents;

/// <summary>
/// الوثائق الناقصة
/// </summary>
public class MissingDocument : AuditableEntity
{
    public int MissingDocumentID { get; set; }

    public int FileID { get; set; }
    public virtual RetirementFile RetirementFile { get; set; } = null!;

    public int DocumentTypeID { get; set; }
    public virtual DocumentType DocumentType { get; set; } = null!;

    public int? PledgeID { get; set; }
    public virtual DocumentPledge? Pledge { get; set; }

    public int? ExemptionID { get; set; }
    public virtual DocumentExemption? Exemption { get; set; }

    public int? AgentID { get; set; }
    public virtual Agent? Agent { get; set; }

    public int? GuardianID { get; set; }
    public virtual Guardian? Guardian { get; set; }

    public int? EntitledID { get; set; }
    public virtual EntitledPerson? EntitledPerson { get; set; }

    public string Status { get; set; } = string.Empty;
    public DateTime? SubmittedAt { get; set; }
    public string? Notes { get; set; }

    public virtual User? CreatedByUser { get; set; }

    public virtual User? UpdatedByUser { get; set; }

    public virtual User? DeletedByUser { get; set; }
}
