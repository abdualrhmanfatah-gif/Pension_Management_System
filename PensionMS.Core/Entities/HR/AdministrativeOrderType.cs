using PensionMS.Core.Entities;

using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.HR;

public class AdministrativeOrderType : AuditableEntity
{
    public int AdministrativeOrderTypeID { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public bool GeneratesServiceHistory { get; set; } = true;


    public virtual User? CreatedByUser { get; set; }

    public virtual User? UpdatedByUser { get; set; }

    public byte[]? RowVersion { get; set; }

    public virtual ICollection<AdministrativeOrder> AdministrativeOrders { get; set; } = new List<AdministrativeOrder>();
}
