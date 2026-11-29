using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Pension.Files;
using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Documents;

/// <summary>
/// إعفاءات الوثائق
/// </summary>
public class DocumentExemption : AuditableEntity
{
    public int ExemptionID { get; set; }

    public int FileID { get; set; }
    public virtual RetirementFile RetirementFile { get; set; } = null!;

    public virtual User? CreatedByUser { get; set; }

    public virtual User? UpdatedByUser { get; set; }

    public string DirectiveSource { get; set; } = string.Empty;
    public DateTime ExemptionDate { get; set; }
    public string? Notes { get; set; }

    public virtual User? DeletedByUser { get; set; }

    public virtual ICollection<MissingDocument> MissingDocuments { get; set; } = new List<MissingDocument>();
    public virtual ICollection<Document> Documents { get; set; } = new List<Document>();
}
