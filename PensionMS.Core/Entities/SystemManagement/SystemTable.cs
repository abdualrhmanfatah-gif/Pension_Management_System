using PensionMS.Core.Entities.Audit;
using PensionMS.Core.Entities.Documents;
using PensionMS.Core.Entities.Notifications;
using PensionMS.Core.Entities.Pension.Files;
using PensionMS.Core.Entities.Security;
using PensionMS.Core.Entities.Synchronization;
namespace PensionMS.Core.Entities.SystemManagement;

/// <summary>
/// جداول النظام
/// </summary>
public class SystemTable
{
    public int TableID { get; set; }

    public string TableNameEn { get; set; } = string.Empty;
    public string TableNameAr { get; set; } = string.Empty;
    public string? Description { get; set; }

    public DateTime CreatedAt { get; set; } = SystemTime.UtcNow;

    public virtual ICollection<TablePermission> TablePermissions { get; set; } = new List<TablePermission>();
    public virtual ICollection<Notification> Notifications { get; set; } = new List<Notification>();
    public virtual ICollection<AuditLog> AuditLogs { get; set; } = new List<AuditLog>();
    public virtual ICollection<SyncQueue> SyncQueues { get; set; } = new List<SyncQueue>();
    public virtual ICollection<DocumentType> DocumentTypes { get; set; } = new List<DocumentType>();
    public virtual ICollection<StatusTransitionLog> StatusTransitionLogs { get; set; } = new List<StatusTransitionLog>();
}
