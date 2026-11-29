using PensionMS.Core.Entities.HR;
using PensionMS.Core.Entities.Financial;
using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Assets;

public class AssetStocktake : AuditableEntity
{
    public int AssetStocktakeID { get; set; }
    public int FiscalYearID { get; set; }
    public DateTime StocktakeDate { get; set; }
    public string Status { get; set; } = "InProgress"; // InProgress, Completed, Verified
    public int CreatedByUserID { get; set; }
    public int? VerifiedByUserID { get; set; }
    public DateTime? VerifiedAt { get; set; }
    public string? Notes { get; set; }

    // Navigation
    public virtual FiscalYear FiscalYear { get; set; } = null!;
    public virtual User? CreatedByUser { get; set; }
    public virtual User? VerifiedByUser { get; set; }
    public virtual ICollection<AssetStocktakeLine> Lines { get; set; } = new List<AssetStocktakeLine>();

    // ISoftDeletable

    public virtual User? UpdatedByUser { get; set; }
}