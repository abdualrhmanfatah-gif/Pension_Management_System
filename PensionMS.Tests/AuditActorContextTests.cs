using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using PensionMS.Core.Constants;
using Microsoft.Extensions.DependencyInjection;
using PensionMS.Core.Entities.Inventory;
using PensionMS.Core.Interfaces;
using PensionMS.Infrastructure.Data;
using PensionMS.Infrastructure.DependencyInjection;
using PensionMS.Infrastructure.Services.Security;

namespace PensionMS.Tests;

public class AuditActorContextTests
{
    [Fact]
    public void BeginVerifiedUser_Anonymous_ReturnsVerifiedActorUntilDisposed()
    {
        var actor = new AuditActorContext(new FakeClaims(0), new HttpContextAccessor());

        Assert.Equal(0, actor.GetActorId());
        var scope = actor.BeginVerifiedUser(7);
        Assert.Equal(7, actor.GetActorId());

        scope.Dispose();
        Assert.Equal(0, actor.GetActorId());
    }

    [Fact]
    public void BeginVerifiedUser_DifferentFromAuthenticatedClaim_Throws()
    {
        var actor = new AuditActorContext(new FakeClaims(7), new HttpContextAccessor());

        var exception = Assert.Throws<InvalidOperationException>(() => actor.BeginVerifiedUser(8));

        Assert.Contains("مختلفة", exception.Message);
        Assert.Equal(7, actor.GetActorId());
    }

    [Fact]
    public void BeginVerifiedUser_SameAsAuthenticatedClaim_IsAllowed()
    {
        var actor = new AuditActorContext(new FakeClaims(7), new HttpContextAccessor());

        using (actor.BeginVerifiedUser(7))
            Assert.Equal(7, actor.GetActorId());

        Assert.Equal(7, actor.GetActorId());
    }

    [Fact]
    public void NestedSameIdentity_IsRefCounted()
    {
        var actor = new AuditActorContext(new FakeClaims(0), new HttpContextAccessor());

        var outer = actor.BeginVerifiedUser(5);
        var inner = actor.BeginVerifiedUser(5);

        outer.Dispose();
        Assert.Equal(5, actor.GetActorId());

        inner.Dispose();
        Assert.Equal(0, actor.GetActorId());
    }

    [Fact]
    public void BeginDifferentIdentityWhileActive_Throws()
    {
        var actor = new AuditActorContext(new FakeClaims(0), new HttpContextAccessor());

        using (actor.BeginVerifiedUser(5))
        {
            Assert.Throws<InvalidOperationException>(() => actor.BeginVerifiedUser(6));
            Assert.Equal(5, actor.GetActorId());
        }

        Assert.Equal(0, actor.GetActorId());
    }

    [Fact]
    public void DoubleDispose_IsNoOp()
    {
        var actor = new AuditActorContext(new FakeClaims(0), new HttpContextAccessor());

        var scope = actor.BeginVerifiedUser(3);
        scope.Dispose();
        scope.Dispose();

        Assert.Equal(0, actor.GetActorId());

        using (actor.BeginVerifiedUser(4))
            Assert.Equal(4, actor.GetActorId());

        Assert.Equal(0, actor.GetActorId());
    }

    [Fact]
    public async Task ConcurrentDispose_DecrementsOnce()
    {
        var actor = new AuditActorContext(new FakeClaims(0), new HttpContextAccessor());

        var scope = actor.BeginVerifiedUser(3);
        var disposals = Enumerable.Range(0, 32).Select(_ => Task.Run(scope.Dispose)).ToArray();
        await Task.WhenAll(disposals);

        Assert.Equal(0, actor.GetActorId());

        using (actor.BeginVerifiedUser(4))
            Assert.Equal(4, actor.GetActorId());

        Assert.Equal(0, actor.GetActorId());
    }

    [Fact]
    public async Task ChildTask_CannotBeginDifferentIdentity()
    {
        var actor = new AuditActorContext(new FakeClaims(0), new HttpContextAccessor());

        using (actor.BeginVerifiedUser(5))
        {
            await Task.Run(() => Assert.Throws<InvalidOperationException>(() => actor.BeginVerifiedUser(6)));
            Assert.Equal(5, actor.GetActorId());
        }

        Assert.Equal(0, actor.GetActorId());
    }

    [Fact]
    public void SeparateContexts_AreIndependent()
    {
        var first = new AuditActorContext(new FakeClaims(0), new HttpContextAccessor());
        var second = new AuditActorContext(new FakeClaims(0), new HttpContextAccessor());

        using (first.BeginVerifiedUser(7))
        using (second.BeginVerifiedUser(8))
        {
            Assert.Equal(7, first.GetActorId());
            Assert.Equal(8, second.GetActorId());
        }

        Assert.Equal(0, first.GetActorId());
        Assert.Equal(0, second.GetActorId());
    }

    [Fact]
    public void OwnerDispose_ClearsActorAndRejectsNewScopes()
    {
        var actor = new AuditActorContext(new FakeClaims(0), new HttpContextAccessor());

        var scope = actor.BeginVerifiedUser(7);

        actor.Dispose();

        Assert.Equal(0, actor.GetActorId());
        Assert.Throws<ObjectDisposedException>(() => actor.BeginVerifiedUser(8));

        scope.Dispose();
        Assert.Equal(0, actor.GetActorId());
    }

    [Fact]
    public void Registration_UsesOneScopedAuditActorContext()
    {
        var services = new ServiceCollection().AddPensionInfrastructureServices();

        Assert.Equal(ServiceLifetime.Scoped, Assert.Single(services, s => s.ServiceType == typeof(AuditActorContext)).Lifetime);
        Assert.Equal(ServiceLifetime.Scoped, Assert.Single(services, s => s.ServiceType == typeof(IAuditActor)).Lifetime);
        Assert.Equal(ServiceLifetime.Scoped, Assert.Single(services, s => s.ServiceType == typeof(IVerifiedUserScope)).Lifetime);
        Assert.Equal(ServiceLifetime.Scoped, Assert.Single(services, s => s.ServiceType == typeof(IAttemptedUserScope)).Lifetime);
        Assert.Equal(ServiceLifetime.Scoped, Assert.Single(services, s => s.ServiceType == typeof(ISystemActorScope)).Lifetime);
        Assert.Equal(ServiceLifetime.Scoped, Assert.Single(services, s => s.ServiceType == typeof(ISystemActorAccountResolver)).Lifetime);
    }

    [Fact]
    public void Registration_SharesOneInstanceBetweenAuditActorAndVerifiedScope()
    {
        var services = new ServiceCollection().AddHttpContextAccessor().AddPensionInfrastructureServices();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var auditActor = scope.ServiceProvider.GetRequiredService<IAuditActor>();
        var verifiedScope = scope.ServiceProvider.GetRequiredService<IVerifiedUserScope>();
        var attemptedScope = scope.ServiceProvider.GetRequiredService<IAttemptedUserScope>();

        Assert.Same(auditActor, verifiedScope);
        Assert.Same(auditActor, attemptedScope);
    }

    [Fact]
    public async Task AuditFieldPopulation_UsesAuditActorInsteadOfClaims()
    {
        var claims = new FakeClaims(0);
        var actor = new AuditActorContext(claims, new HttpContextAccessor());
        var options = new DbContextOptionsBuilder<PensionDbContext>()
            .UseInMemoryDatabase($"audit-actor-{Guid.NewGuid():N}")
            .Options;

        await using var db = new PensionDbContext(options, actor);
        using (actor.BeginVerifiedUser(9))
        {
            db.InventoryItems.Add(new InventoryItem
            {
                ItemName = "اختبار فاعل التدقيق",
                ItemCode = $"ACTOR-{Guid.NewGuid():N}",
                Unit = "قطعة"
            });
            await db.SaveChangesAsync();
        }

        var item = await db.InventoryItems.SingleAsync();
        Assert.Equal(9, item.CreatedByUserID);
    }

    [Fact]
    public void BeginAttemptedUser_Anonymous_ReturnsAttemptedActorUntilDisposed()
    {
        var actor = new AuditActorContext(new FakeClaims(0), new HttpContextAccessor());

        Assert.Equal(0, actor.GetActorId());
        using (actor.BeginAttemptedUser(12))
            Assert.Equal(12, actor.GetActorId());

        Assert.Equal(0, actor.GetActorId());
    }

    [Fact]
    public void BeginAttemptedUser_DifferentFromAuthenticatedClaim_Throws()
    {
        var actor = new AuditActorContext(new FakeClaims(7), new HttpContextAccessor());

        var exception = Assert.Throws<InvalidOperationException>(() => actor.BeginAttemptedUser(8));

        Assert.Contains("مختلفة", exception.Message);
        Assert.Equal(7, actor.GetActorId());
    }

    [Fact]
    public void AttemptedScope_CannotBeMixedWithVerifiedScope()
    {
        var actor = new AuditActorContext(new FakeClaims(0), new HttpContextAccessor());

        using (actor.BeginVerifiedUser(5))
            Assert.Throws<InvalidOperationException>(() => actor.BeginAttemptedUser(5));

        using (actor.BeginAttemptedUser(6))
            Assert.Throws<InvalidOperationException>(() => actor.BeginVerifiedUser(6));

        Assert.Equal(0, actor.GetActorId());
    }

    [Fact]
    public void NestedSameAttemptedUser_IsRefCounted()
    {
        var actor = new AuditActorContext(new FakeClaims(0), new HttpContextAccessor());

        var outer = actor.BeginAttemptedUser(3);
        var inner = actor.BeginAttemptedUser(3);

        outer.Dispose();
        Assert.Equal(3, actor.GetActorId());

        inner.Dispose();
        Assert.Equal(0, actor.GetActorId());
    }

    [Fact]
    public async Task AuditFieldPopulation_UsesAttemptedActorWithoutAuthenticating()
    {
        var claims = new FakeClaims(0);
        var actor = new AuditActorContext(claims, new HttpContextAccessor());
        var options = new DbContextOptionsBuilder<PensionDbContext>()
            .UseInMemoryDatabase($"attempted-actor-{Guid.NewGuid():N}")
            .Options;

        await using var db = new PensionDbContext(options, actor);
        using (actor.BeginAttemptedUser(11))
        {
            db.InventoryItems.Add(new InventoryItem
            {
                ItemName = "اختبار فاعل محاولة الدخول",
                ItemCode = $"ATTEMPT-{Guid.NewGuid():N}",
                Unit = "قطعة"
            });
            await db.SaveChangesAsync();
        }

        var item = await db.InventoryItems.SingleAsync();
        Assert.Equal(11, item.CreatedByUserID);
        Assert.Equal(0, claims.GetCurrentUserId());
    }

    [Fact]
    public void BeginSystemActor_Anonymous_SetsSystemActorUntilDisposed()
    {
        var actor = new AuditActorContext(new FakeClaims(0), new HttpContextAccessor());

        using (actor.BeginSystemActor(7, SystemActorName.NotificationOutboxProcessor))
        {
            Assert.Equal(7, actor.GetActorId());
            var info = actor.GetActorInfo();
            Assert.Equal(AuditActorType.System, info.ActorType);
            Assert.Equal("NotificationOutboxProcessor", info.ActorName);
            Assert.Equal(AuditScopeState.None, info.ScopeState);
        }

        Assert.Equal(0, actor.GetActorId());
        var defaultInfo = actor.GetActorInfo();
        Assert.Equal(AuditActorType.User, defaultInfo.ActorType);
        Assert.Null(defaultInfo.ActorName);
    }

    [Fact]
    public void BeginSystemActor_AuthenticatedClaim_Throws()
    {
        var actor = new AuditActorContext(new FakeClaims(7), new HttpContextAccessor());

        Assert.Throws<InvalidOperationException>(() =>
            actor.BeginSystemActor(8, SystemActorName.NotificationOutboxProcessor));

        Assert.Equal(7, actor.GetActorId());
    }

    [Fact]
    public void BeginSystemActor_HttpContext_Throws()
    {
        var httpContextAccessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        var actor = new AuditActorContext(new FakeClaims(0), httpContextAccessor);

        Assert.Throws<InvalidOperationException>(() =>
            actor.BeginSystemActor(7, SystemActorName.NotificationOutboxProcessor));

        Assert.Equal(0, actor.GetActorId());
    }

    [Fact]
    public void BeginSystemActor_HttpContextAuthenticated_Throws()
    {
        var httpContextAccessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        httpContextAccessor.HttpContext.User = new System.Security.Claims.ClaimsPrincipal(
            new System.Security.Claims.ClaimsIdentity(
                new[] { new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, "7") },
                "Test"));

        var actor = new AuditActorContext(new FakeClaims(0), httpContextAccessor);

        Assert.Throws<InvalidOperationException>(() =>
            actor.BeginSystemActor(7, SystemActorName.NotificationOutboxProcessor));
    }

    [Fact]
    public void NestedSameSystemActor_IsRefCounted()
    {
        var actor = new AuditActorContext(new FakeClaims(0), new HttpContextAccessor());

        var outer = actor.BeginSystemActor(5, SystemActorName.NotificationOutboxProcessor);
        var inner = actor.BeginSystemActor(5, SystemActorName.NotificationOutboxProcessor);

        outer.Dispose();
        Assert.Equal(5, actor.GetActorId());

        inner.Dispose();
        Assert.Equal(0, actor.GetActorId());
    }

    [Fact]
    public void SystemActor_CannotMixWithVerifiedOrAttempted()
    {
        var actor = new AuditActorContext(new FakeClaims(0), new HttpContextAccessor());

        using (actor.BeginVerifiedUser(5))
            Assert.Throws<InvalidOperationException>(() =>
                actor.BeginSystemActor(5, SystemActorName.NotificationOutboxProcessor));

        using (actor.BeginSystemActor(6, SystemActorName.NotificationOutboxProcessor))
            Assert.Throws<InvalidOperationException>(() => actor.BeginVerifiedUser(6));

        using (actor.BeginAttemptedUser(7))
            Assert.Throws<InvalidOperationException>(() =>
                actor.BeginSystemActor(7, SystemActorName.NotificationOutboxProcessor));

        Assert.Equal(0, actor.GetActorId());
    }

    private sealed class FakeClaims(int userId) : ICurrentUserContext
    {
        public int GetCurrentUserId() => userId;
    }
}
