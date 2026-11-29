using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Tracking;

/// <summary>
/// تعليقات على سجل الإنجاز/المعوق
/// </summary>
public class TrackingComment : AuditableEntity
{
    public int ID { get; set; }

    public int TrackingRecordId { get; set; }
    public virtual AchievementObstacle Record { get; set; } = null!;

    public string Comment { get; set; } = string.Empty;

    public int CreatedByUserID { get; set; }
    public virtual User? CreatedByUser { get; set; }





    public virtual User? UpdatedByUser { get; set; }
    public byte[]? RowVersion { get; set; }
}