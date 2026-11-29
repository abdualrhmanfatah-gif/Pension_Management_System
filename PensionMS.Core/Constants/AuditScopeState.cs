namespace PensionMS.Core.Constants;

/// <summary>
/// حالة نطاق التدقيق الحالية (داخلية فقط، لا تُحفظ في AuditLogs).
/// </summary>
public enum AuditScopeState : byte
{
    None = 0,
    Verified = 1,
    Attempted = 2
}