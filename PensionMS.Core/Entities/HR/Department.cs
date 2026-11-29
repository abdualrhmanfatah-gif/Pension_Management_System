using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Tracking;

using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.HR;

public class Department : AuditableEntity
{
    public int DepartmentID { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;


    public virtual User? CreatedByUser { get; set; }

    public virtual User? UpdatedByUser { get; set; }

    public byte[]? RowVersion { get; set; }

    public virtual ICollection<Section> Sections { get; set; } = new List<Section>();
    public virtual ICollection<Employee> Employees { get; set; } = new List<Employee>();
    public virtual ICollection<AchievementObstacle> AchievementObstacles { get; set; } = new List<AchievementObstacle>();
}
