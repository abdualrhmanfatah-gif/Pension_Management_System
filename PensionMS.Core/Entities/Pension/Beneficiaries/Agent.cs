using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Documents;
using PensionMS.Core.Entities.Payments;
using PensionMS.Core.Entities.Pension.Files;
using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Pension.Beneficiaries;

public enum AgentScope
{
    Retiree = 1,
    AllEntitled = 2,
    SpecificEntitled = 3
}

/// <summary>
/// الوكلاء
/// </summary>
public class Agent : AuditableEntity
{
    public int AgentID { get; set; }

    public int FileID { get; set; }
    public virtual RetirementFile RetirementFile { get; set; } = null!;

    /// <summary>
    /// المستحق المرتبط — NULL = وكيل عام للملف
    /// </summary>
    public int? EntitledID { get; set; }
    // Null preserves the scope of agencies registered before explicit scope selection.
    public AgentScope? AgencyScope { get; set; }
    public virtual EntitledPerson? EntitledPerson { get; set; }

    public string FullName { get; set; } = string.Empty;
    public string NationalID { get; set; } = string.Empty;
    public string? PersonalPhotoPath { get; set; }
    public string? Phone { get; set; }
    public string? AgencyNumber { get; set; }
    public DateTime? AgencyDate { get; set; }
    public DateTime? AgencyEndDate { get; set; }
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;

    public PendingReviewStatus PendingReviewStatus { get; set; } = PendingReviewStatus.None;

    public virtual User? CreatedByUser { get; set; }

    public virtual User? UpdatedByUser { get; set; }

    public byte[]? RowVersion { get; set; }

    public virtual ICollection<Document> Documents { get; set; } = new List<Document>();
    public virtual ICollection<SalaryRecipient> SalaryRecipients { get; set; } = new List<SalaryRecipient>();
}
