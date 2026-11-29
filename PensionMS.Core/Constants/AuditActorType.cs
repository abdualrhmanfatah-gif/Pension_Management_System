namespace PensionMS.Core.Constants;

/// <summary>
/// نوع فاعل التدقيق (يُحفظ في AuditLogs.ActorType).
/// </summary>
public enum AuditActorType : byte
{
    User = 0,
    System = 1
}