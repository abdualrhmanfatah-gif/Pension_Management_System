using PensionMS.Core.Entities;
using PensionMS.Core.Interfaces;
using PensionMS.Core.Entities.HR;
using PensionMS.Core.Entities.Assets;
using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Inventory;

public class InventoryCustody : AuditableEntity
{
    public int InventoryCustodyID { get; set; }
    public int AssetID { get; set; }
    public virtual FixedAsset Asset { get; set; } = null!;
    public int EmployeeID { get; set; }
    public virtual Employee Employee { get; set; } = null!;
    public int Quantity { get; set; } = 1;
    public DateTime AssignedDate { get; set; }
    public DateTime? ReturnedDate { get; set; }
    public CustodyStatus Status { get; set; } = CustodyStatus.Active;
    public int? AssignedByUserID { get; set; }
    public virtual User? AssignedByUser { get; set; }
    public int? ReturnedToUserID { get; set; }
    public virtual User? ReturnedToUser { get; set; }
    public string? Notes { get; set; }

    public byte[]? RowVersion { get; set; }

    public virtual User? CreatedByUser { get; set; }
    public virtual User? UpdatedByUser { get; set; }
}
