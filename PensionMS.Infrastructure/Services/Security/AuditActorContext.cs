using Microsoft.AspNetCore.Http;
using PensionMS.Core.Constants;
using PensionMS.Core.Interfaces;

namespace PensionMS.Infrastructure.Services.Security;

/// <summary>
/// Scoped audit actor with an optional temporary identity. Claims remain owned by
/// <see cref="ICurrentUserContext"/>; this type only decides the audit actor and
/// never grants authentication or permission.
/// </summary>
public sealed class AuditActorContext(ICurrentUserContext currentUser, IHttpContextAccessor httpContextAccessor)
    : IAuditActor, IVerifiedUserScope, IAttemptedUserScope, IDisposable
{
    private readonly record struct ActorSnapshot(
        int UserId,
        AuditActorType ActorType,
        string? ActorName,
        AuditScopeState ScopeState);

    private static readonly ActorSnapshot DefaultSnapshot =
        new(0, AuditActorType.User, null, AuditScopeState.None);

    private readonly object _gate = new();
    private ActorSnapshot _current = DefaultSnapshot;
    private int _depth;
    private bool _ownerDisposed;

    public int GetActorId() => GetActorInfo().UserId;

    public AuditActorInfo GetActorInfo()
    {
        lock (_gate)
        {
            if (_depth > 0)
            {
                return new AuditActorInfo(
                    _current.UserId,
                    _current.ActorType,
                    _current.ActorName,
                    _current.ScopeState);
            }

            return new AuditActorInfo(
                currentUser.GetCurrentUserId(),
                AuditActorType.User,
                null,
                AuditScopeState.None);
        }
    }

    public IDisposable BeginVerifiedUser(int userId) =>
        Begin(userId, AuditActorType.User, null, AuditScopeState.Verified);

    public IDisposable BeginAttemptedUser(int userId) =>
        Begin(userId, AuditActorType.User, null, AuditScopeState.Attempted);

    public IDisposable BeginSystemActor(int userId, SystemActorName name)
    {
        if (userId <= 0)
            throw new ArgumentOutOfRangeException(nameof(userId));

        if (!Enum.IsDefined(typeof(SystemActorName), name))
            throw new ArgumentOutOfRangeException(nameof(name));

        return Begin(userId, AuditActorType.System, name.ToString(), AuditScopeState.None);
    }

    private IDisposable Begin(
        int userId,
        AuditActorType actorType,
        string? actorName,
        AuditScopeState scopeState)
    {
        if (userId <= 0)
            throw new ArgumentOutOfRangeException(nameof(userId));

        lock (_gate)
        {
            if (_ownerDisposed)
                throw new ObjectDisposedException(nameof(AuditActorContext));

            var claimUserId = currentUser.GetCurrentUserId();
            // هوية النظام (SystemActor) مخصصة لعمليات الخلفية (Jobs) فقط، ولا يجوز إنشاؤها
            // داخل طلب HTTP. أما نطاقات المستخدم (Verified/Attempted) فتُستخدم أثناء
            // تسجيل الدخول والطلبات العادية، لذا لا نمنعها لمجرد وجود HttpContext.
            if (actorType == AuditActorType.System && httpContextAccessor.HttpContext is not null)
                throw new InvalidOperationException("لا يمكن إنشاء هوية نظام ضمن طلب HTTP.");

            if (claimUserId > 0)
            {
                if (actorType == AuditActorType.System || claimUserId != userId)
                    throw new InvalidOperationException("لا يمكن إنشاء هوية تدقيق مختلفة عن هوية المستخدم المصادق عليه.");
            }

            if (_depth > 0 &&
                (_current.UserId != userId ||
                 _current.ActorType != actorType ||
                 _current.ActorName != actorName ||
                 _current.ScopeState != scopeState))
            {
                throw new InvalidOperationException("لا يمكن تبديل فاعل التدقيق داخل نطاق نشط.");
            }

            if (_depth++ == 0)
            {
                _current = new ActorSnapshot(userId, actorType, actorName, scopeState);
            }

            return new Scope(this);
        }
    }

    private void End()
    {
        lock (_gate)
        {
            if (_ownerDisposed || _depth == 0)
                return;

            if (--_depth == 0)
                _current = DefaultSnapshot;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _ownerDisposed = true;
            _current = DefaultSnapshot;
            _depth = 0;
        }
    }

    private sealed class Scope : IDisposable
    {
        private AuditActorContext? _owner;

        internal Scope(AuditActorContext owner) => _owner = owner;

        public void Dispose()
        {
            var owner = Interlocked.Exchange(ref _owner, null);
            owner?.End();
        }
    }
}
