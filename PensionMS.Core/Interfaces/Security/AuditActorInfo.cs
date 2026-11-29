using PensionMS.Core.Constants;

namespace PensionMS.Core.Interfaces;

/// <summary>
/// معلومات فاعل التدقيق. <see cref="ActorType"/> يُحفظ في AuditLogs،
/// بينما <see cref="ScopeState"/> حالة داخلية (Verified/Attempted) ولا تُحفظ.
/// </summary>
public sealed record AuditActorInfo(
    int UserId,
    AuditActorType ActorType,
    string? ActorName,
    AuditScopeState ScopeState);