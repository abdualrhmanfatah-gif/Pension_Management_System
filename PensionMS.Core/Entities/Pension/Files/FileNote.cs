using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Documents;
using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Pension.Files;

/// <summary>
/// ملاحظات الملفات
/// </summary>
public class FileNote : AuditableEntity
{
    public int NoteID { get; set; }

    public int FileID { get; set; }
    public virtual RetirementFile RetirementFile { get; set; } = null!;

    public virtual User? CreatedByUser { get; set; }

    public virtual User? UpdatedByUser { get; set; }

    public int? ResolvedByUserID { get; set; }
    public virtual User? ResolvedByUser { get; set; }

    public string NoteText { get; set; } = string.Empty;
    public string NoteType { get; set; } = string.Empty;
    public byte Priority { get; set; }
    public bool IsResolved { get; set; }
    public DateTime? ResolvedAt { get; set; }

    public byte[]? RowVersion { get; set; }

    public virtual ICollection<Document> Documents { get; set; } = new List<Document>();
}
