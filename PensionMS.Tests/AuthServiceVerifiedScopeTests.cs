using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using PensionMS.Core.DTOs.Auth;
using PensionMS.Core.Entities.Security;
using PensionMS.Core.Interfaces;
using PensionMS.Infrastructure.Data;
using PensionMS.Infrastructure.Repositories;
using PensionMS.Infrastructure.Services.Security;

namespace PensionMS.Tests;

public class AuthServiceVerifiedScopeTests
{
    [Fact]
    public async Task SuccessfulLogin_PersistsSecurityWritesUnderVerifiedScope()
    {
        var claims = new FakeClaims(0);
        var actor = new AuditActorContext(claims, new HttpContextAccessor());
        var scope = new RecordingVerifiedScope(actor);
        var attempted = new RecordingAttemptedScope(actor);
        var options = new DbContextOptionsBuilder<PensionDbContext>()
            .UseInMemoryDatabase($"auth-login-{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        await using var db = new PensionDbContext(options, actor);
        using (actor.BeginVerifiedUser(99))
        {
            db.Users.Add(new User
            {
                Username = "tester",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("secret"),
                FullName = "Test User",
                IsActive = true
            });
            await db.SaveChangesAsync();
        }

        using var unit = new UnitOfWork(db);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["JwtSettings:SecretKey"] = "pensionms-test-signing-key-0123456789-abcdef",
            ["JwtSettings:Issuer"] = "test-issuer",
            ["JwtSettings:Audience"] = "test-audience",
            ["JwtSettings:ExpiryInMinutes"] = "60",
            ["JwtSettings:RefreshTokenExpiryInDays"] = "7"
        }).Build();

        var service = new AuthService(unit, configuration, NullLogger<AuthService>.Instance, scope, attempted);

        var response = await service.LoginAsync(new LoginRequest
        {
            Username = "tester",
            Password = "secret",
            DeviceID = "test-device"
        });

        Assert.True(response.IsSuccess);
        Assert.Equal(1, scope.BeginCount);
        Assert.Equal(0, attempted.BeginCount);
        Assert.Equal(response.UserID!.Value, scope.LastUserId);
        Assert.Single(await db.LoginHistories.ToListAsync());
        Assert.Single(await db.RefreshTokens.ToListAsync());
        Assert.Single(await db.DeviceRegistrations.ToListAsync());
    }

    [Fact]
    public async Task FailedPassword_UsesAttemptedActor_IncrementsCounter_AndRecordsFailure()
    {
        var claims = new FakeClaims(0);
        var actor = new AuditActorContext(claims, new HttpContextAccessor());
        var verified = new RecordingVerifiedScope(actor);
        var attempted = new RecordingAttemptedScope(actor);
        var options = new DbContextOptionsBuilder<PensionDbContext>()
            .UseInMemoryDatabase($"auth-failed-{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        await using var db = new PensionDbContext(options, actor);
        var userId = await SeedUserAsync(db, actor, 0);
        using var unit = new UnitOfWork(db);
        var service = new AuthService(unit, BuildConfiguration(), NullLogger<AuthService>.Instance, verified, attempted);

        var response = await service.LoginAsync(new LoginRequest
        {
            Username = "tester",
            Password = "wrong",
            IPAddress = "10.0.0.1"
        });

        Assert.False(response.IsSuccess);
        Assert.Equal(0, verified.BeginCount);
        Assert.Equal(1, attempted.BeginCount);
        Assert.Equal(userId, attempted.LastUserId);
        Assert.Equal(0, actor.GetActorId());

        var user = await db.Users.SingleAsync();
        Assert.Equal(1, user.FailedLoginAttempts);
        Assert.False(user.IsLocked);
        var history = Assert.Single(await db.LoginHistories.ToListAsync());
        Assert.Equal(userId, history.UserID);
        Assert.False(history.IsSuccessful);
        Assert.Equal("tester", history.AttemptedUsername);
        Assert.Equal("10.0.0.1", history.IPAddress);
        Assert.Contains("غير صحيحة", history.FailureReason);
        Assert.Empty(await db.Notifications.ToListAsync());
    }

    [Fact]
    public async Task FailedPassword_AtThreshold_LocksAndNotifiesOnce()
    {
        var claims = new FakeClaims(0);
        var actor = new AuditActorContext(claims, new HttpContextAccessor());
        var attempted = new RecordingAttemptedScope(actor);
        var options = new DbContextOptionsBuilder<PensionDbContext>()
            .UseInMemoryDatabase($"auth-lock-{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        await using var db = new PensionDbContext(options, actor);
        await SeedUserAsync(db, actor, 4);
        using var unit = new UnitOfWork(db);
        var service = new AuthService(unit, BuildConfiguration(), NullLogger<AuthService>.Instance,
            new RecordingVerifiedScope(actor), attempted);

        var response = await service.LoginAsync(new LoginRequest { Username = "tester", Password = "wrong" });

        Assert.False(response.IsSuccess);
        Assert.Equal(1, attempted.BeginCount);
        var user = await db.Users.SingleAsync();
        Assert.Equal(5, user.FailedLoginAttempts);
        Assert.True(user.IsLocked);
        Assert.NotNull(user.LockedUntil);
        Assert.Single(await db.Notifications.ToListAsync());
        Assert.Single(await db.LoginHistories.ToListAsync());
    }

    [Fact]
    public async Task FailedPassword_AtAlreadyReachedThreshold_DoesNotNotifyAgain()
    {
        var claims = new FakeClaims(0);
        var actor = new AuditActorContext(claims, new HttpContextAccessor());
        var options = new DbContextOptionsBuilder<PensionDbContext>()
            .UseInMemoryDatabase($"auth-threshold-{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        await using var db = new PensionDbContext(options, actor);
        await SeedUserAsync(db, actor, 5);
        using var unit = new UnitOfWork(db);
        var service = new AuthService(unit, BuildConfiguration(), NullLogger<AuthService>.Instance,
            new RecordingVerifiedScope(actor), new RecordingAttemptedScope(actor));

        await service.LoginAsync(new LoginRequest { Username = "tester", Password = "wrong" });

        Assert.Empty(await db.Notifications.ToListAsync());
        Assert.Equal(6, (await db.Users.SingleAsync()).FailedLoginAttempts);
    }

    [Fact]
    public async Task FailedPassword_AuthenticatedClaimForAnotherUser_IsRejected()
    {
        var claims = new FakeClaims(42);
        var actor = new AuditActorContext(claims, new HttpContextAccessor());
        var options = new DbContextOptionsBuilder<PensionDbContext>()
            .UseInMemoryDatabase($"auth-claim-mismatch-{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        await using var db = new PensionDbContext(options, actor);
        await SeedUserAsync(db, actor, 0, scopeActor: null);
        using var unit = new UnitOfWork(db);
        var service = new AuthService(unit, BuildConfiguration(), NullLogger<AuthService>.Instance,
            new RecordingVerifiedScope(actor), new RecordingAttemptedScope(actor));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.LoginAsync(new LoginRequest { Username = "tester", Password = "wrong" }));
        Assert.Equal(0, (await db.Users.SingleAsync()).FailedLoginAttempts);
        Assert.Empty(await db.LoginHistories.ToListAsync());
    }

    private static IConfiguration BuildConfiguration() => new ConfigurationBuilder().AddInMemoryCollection(
        new Dictionary<string, string?>
        {
            ["JwtSettings:SecretKey"] = "pensionms-test-signing-key-0123456789-abcdef",
            ["JwtSettings:Issuer"] = "test-issuer",
            ["JwtSettings:Audience"] = "test-audience",
            ["JwtSettings:ExpiryInMinutes"] = "60",
            ["JwtSettings:RefreshTokenExpiryInDays"] = "7"
        }).Build();

    private static async Task<int> SeedUserAsync(PensionDbContext db, AuditActorContext actor, int failedAttempts,
        int? scopeActor = 99)
    {
        var user = new User
        {
            Username = "tester",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("secret"),
            FullName = "Test User",
            IsActive = true,
            FailedLoginAttempts = failedAttempts
        };
        var scope = scopeActor.HasValue ? actor.BeginVerifiedUser(scopeActor.Value) : null;
        try
        {
            db.Users.Add(user);
            await db.SaveChangesAsync();
        }
        finally
        {
            scope?.Dispose();
        }
        return user.UserID;
    }

    private sealed class FakeClaims(int userId) : ICurrentUserContext
    {
        public int GetCurrentUserId() => userId;
    }

    private sealed class RecordingVerifiedScope(AuditActorContext actor) : IVerifiedUserScope
    {
        public int BeginCount { get; private set; }
        public int LastUserId { get; private set; }

        public IDisposable BeginVerifiedUser(int userId)
        {
            BeginCount++;
            LastUserId = userId;
            return actor.BeginVerifiedUser(userId);
        }
    }

    private sealed class RecordingAttemptedScope(AuditActorContext actor) : IAttemptedUserScope
    {
        public int BeginCount { get; private set; }
        public int LastUserId { get; private set; }

        public IDisposable BeginAttemptedUser(int userId)
        {
            BeginCount++;
            LastUserId = userId;
            return actor.BeginAttemptedUser(userId);
        }
    }
}
