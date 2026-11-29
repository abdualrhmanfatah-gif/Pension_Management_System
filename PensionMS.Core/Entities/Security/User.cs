using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Lookups;
using PensionMS.Core.Entities.Notifications;

using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Security;

/// <summary>
/// المستخدمون
/// </summary>
public class User : AuditableEntity
{
    public int UserID { get; set; }

    public int? RoleID { get; set; }
    public virtual Role? Role { get; set; }

    public int? BranchID { get; set; }
    public virtual PensionFundBranch? Branch { get; set; }

    public virtual User? CreatedByUser { get; set; }

    public string FullName { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string PasswordHash { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public bool IsSystem { get; set; }
    public DateTime? LastLogin { get; set; }
    public int FailedLoginAttempts { get; set; }
    public bool IsLocked { get; set; }
    public DateTime? LockedUntil { get; set; }
    public DateTime? PasswordChangedAt { get; set; }
    public bool MustChangePassword { get; set; }
    public string? RefreshToken { get; set; }
    public DateTime? RefreshTokenExpiryTime { get; set; }



    public virtual User? UpdatedByUser { get; set; }
    public virtual User? DeletedByUser { get; set; }

    public virtual ICollection<User> CreatedUsers { get; set; } = new List<User>();
    public virtual ICollection<User> DeletedUsers { get; set; } = new List<User>();
    public virtual ICollection<DeviceRegistration> DeviceRegistrations { get; set; } = new List<DeviceRegistration>();
    public virtual ICollection<Notification> Notifications { get; set; } = new List<Notification>();
    public virtual ICollection<Notification> TriggeredNotifications { get; set; } = new List<Notification>();
    public virtual ICollection<LoginHistory> LoginHistories { get; set; } = new List<LoginHistory>();
    public virtual ICollection<UserRoleAssignment> UserRoleAssignments { get; set; } = new List<UserRoleAssignment>();
    public virtual ICollection<UserPermission> UserPermissions { get; set; } = new List<UserPermission>();
}