using PensionMS.Core.Entities.Settlements;
namespace PensionMS.Core.Entities.Lookups;

/// <summary>
/// فئات المتقاعدين
/// </summary>
public class RetireeCategory
{
    public int CategoryID { get; set; }

    public string CategoryName { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; } = SystemTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }

    public virtual ICollection<MinistryApprovalItem> MinistryApprovalItems { get; set; } = new List<MinistryApprovalItem>();
}
