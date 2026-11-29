using PensionMS.Core.Entities;
using PensionMS.Core.Entities.HR;
using PensionMS.Core.Entities.Documents;
using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Tracking;

/// <summary>
/// سجلات الإنجازات والمعوقات
/// </summary>
public class AchievementObstacle : AuditableEntity
{
    public int ID { get; set; }

    public string Number { get; set; } = string.Empty;

    public AchievementObstacleType Type { get; set; }

    public string Title { get; set; } = string.Empty;

    public string? Description { get; set; }

    public TrackingStatus Status { get; set; } = TrackingStatus.New;

    public int OwnerUserID { get; set; }
    public virtual User OwnerUser { get; set; } = null!;

    public int? DepartmentID { get; set; }
    public virtual Department? Department { get; set; }

    public int? EmployeeID { get; set; }
    public virtual Employee? Employee { get; set; }

    public int CreatedByUserID { get; set; }
    public virtual User? CreatedByUser { get; set; }


    public virtual User? UpdatedByUser { get; set; }



    public virtual ICollection<TrackingComment> Comments { get; set; } = new List<TrackingComment>();
    public virtual ICollection<Document> Documents { get; set; } = new List<Document>();
}