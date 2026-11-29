using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Pension.Beneficiaries;

/// <summary>
/// جدول وسيط لربط الوصي بأكثر من قاصر (Many-to-Many)
/// </summary>
public class GuardianEntitledPerson : AuditableEntity
{
    public int GuardianID { get; set; }
    public virtual Guardian Guardian { get; set; } = null!;

    public int EntitledID { get; set; }
    public virtual EntitledPerson EntitledPerson { get; set; } = null!;

    public bool IsActive { get; set; } = true;
    public DateTime StartDate { get; set; }
    public DateTime? EndDate { get; set; }

    public virtual User? CreatedByUser { get; set; }

    public virtual User? UpdatedByUser { get; set; }

    public byte[]? RowVersion { get; set; }
}
