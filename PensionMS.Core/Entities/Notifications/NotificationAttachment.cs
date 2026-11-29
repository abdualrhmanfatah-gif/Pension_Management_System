using System.ComponentModel.DataAnnotations;
using PensionMS.Core.Entities;

using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Notifications;

/// <summary>
/// مرفقات الإشعارات
/// </summary>
public class NotificationAttachment : AuditableEntity
{
    [Key]
    public int AttachmentID { get; set; }

    public long NotificationID { get; set; }
    public virtual Notification Notification { get; set; } = null!;

    public string FileName { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public string MimeType { get; set; } = string.Empty;
    public long FileSize { get; set; }

    public DateTime UploadedAt { get; set; } = SystemTime.UtcNow;


    public virtual User? CreatedByUser { get; set; }

    public virtual User? UpdatedByUser { get; set; }
}