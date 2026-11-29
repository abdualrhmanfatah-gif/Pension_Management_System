using PensionMS.Core.Constants;
using PensionMS.Core.Interfaces;

namespace PensionMS.Infrastructure.Services.Security;

/// <summary>
/// يحل حساب النظام ثم يفتح نطاق هوية النظام داخل AuditActorContext.
/// </summary>
public sealed class SystemActorScope(
    ISystemActorAccountResolver accountResolver,
    AuditActorContext actorContext) : ISystemActorScope
{
    public async Task<IDisposable> BeginSystemActorAsync(
        SystemActorName name,
        CancellationToken cancellationToken = default)
    {
        var userId = await accountResolver.GetSystemUserIdAsync(cancellationToken);
        return actorContext.BeginSystemActor(userId, name);
    }
}