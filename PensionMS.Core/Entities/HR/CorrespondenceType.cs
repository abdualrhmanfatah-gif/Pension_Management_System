using PensionMS.Core.Entities;

using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.HR;

/// <summary>
/// جدول المرجعية لأنواع المراسلات (صادر، وارد، أمر إداري، إلخ)
/// </summary>
public class CorrespondenceType : AuditableEntity
{
    public int CorrespondenceTypeID { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;


    public virtual User? CreatedByUser { get; set; }

    public virtual User? UpdatedByUser { get; set; }

    public byte[]? RowVersion { get; set; }

    public virtual ICollection<Correspondence> Correspondences { get; set; } = new List<Correspondence>();
}
