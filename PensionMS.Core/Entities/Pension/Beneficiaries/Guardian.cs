using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Documents;
using PensionMS.Core.Entities.Payments;
using PensionMS.Core.Entities.Pension.Files;
using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Pension.Beneficiaries;

/// <summary>
/// الأوصياء
/// </summary>
public class Guardian : AuditableEntity
{
    public int GuardianID { get; set; }

    public int FileID { get; set; }
    public virtual RetirementFile RetirementFile { get; set; } = null!;

    public string FullName { get; set; } = string.Empty;
    public string NationalID { get; set; } = string.Empty;
    public string? PersonalPhotoPath { get; set; }
    public string? Phone { get; set; }
    public string GuardianshipDocNumber { get; set; } = string.Empty;
    public DateTime StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    public bool IsActive { get; set; } = true;

    public PendingReviewStatus PendingReviewStatus { get; set; } = PendingReviewStatus.None;

    public virtual User? CreatedByUser { get; set; }

    public virtual User? UpdatedByUser { get; set; }

    public byte[]? RowVersion { get; set; }

    public virtual ICollection<GuardianEntitledPerson> GuardianEntitledPersons { get; set; } = new List<GuardianEntitledPerson>();
    public virtual ICollection<Document> Documents { get; set; } = new List<Document>();
    public virtual ICollection<SalaryRecipient> SalaryRecipients { get; set; } = new List<SalaryRecipient>();
}
