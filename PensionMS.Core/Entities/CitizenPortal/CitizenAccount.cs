using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Pension.Beneficiaries;
using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.CitizenPortal;

/// <summary>
/// حساب المتقاعد (CitizenAccount) - لإدارة الدخول للبوابة الإلكترونية
/// </summary>
public class CitizenAccount : AuditableEntity
{
    public int CitizenAccountID { get; set; }
    
    public int RetireeID { get; set; }
    public virtual Retiree Retiree { get; set; } = null!;
    
    // مصادقة OTP عبر الهاتف
    public string PhoneNumber { get; set; } = string.Empty;  // مطابق لـ Retiree.Phone
    public string NationalID { get; set; } = string.Empty;   // مطابق لـ Retiree.NationalID
    
    public bool IsActive { get; set; } = true;
    public bool IsVerified { get; set; }            // تم التحقق من الهوية
    public DateTime? LastLoginAt { get; set; }
    public int FailedOtpAttempts { get; set; }
    public DateTime? LockedUntil { get; set; }
    
    // Refresh Token للجلسة
    public string? RefreshToken { get; set; }
    public DateTime? RefreshTokenExpiry { get; set; }
    


    public virtual User? CreatedByUser { get; set; }

    public virtual User? UpdatedByUser { get; set; }
    public virtual User? DeletedByUser { get; set; }
}