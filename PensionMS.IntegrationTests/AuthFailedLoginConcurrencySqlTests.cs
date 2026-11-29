using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PensionMS.API.Interceptors;
using PensionMS.Core.Constants;
using PensionMS.Core.DTOs.Auth;
using PensionMS.Core.Entities.Security;
using PensionMS.Core.Interfaces;
using PensionMS.Infrastructure.Data;
using PensionMS.Infrastructure.Repositories;
using PensionMS.Infrastructure.Services.Security;

namespace PensionMS.IntegrationTests;

public class AuthFailedLoginConcurrencySqlTests(SqlTestDatabase database) : IClassFixture<SqlTestDatabase>
{
    [Fact]
    public async Task ConcurrentFailedLogins_SerializeCounterAndAuditAttemptedActor()
    {
        const int attempts = 5;
        const string username = "concurrent-failed-user";
        var passwordHash = BCrypt.Net.BCrypt.HashPassword("secret");

        int adminId;
        int userId;
        await using (var seed = database.OpenContext())
        {
            var admin = new User
            {
                Username = "concurrent-admin",
                FullName = "مدير",
                PasswordHash = passwordHash,
                IsActive = true
            };
            var target = new User
            {
                Username = username,
                FullName = "مستخدم اختبار",
                PasswordHash = passwordHash,
                IsActive = true
            };
            seed.Users.AddRange(admin, target);
            await seed.SaveChangesAsync();
            adminId = admin.UserID;
            userId = target.UserID;
        }

        // AuthService notifies UserID = 1, so the isolated test database must own that synthetic user.
        Assert.Equal(1, adminId);

        using var provider = new ServiceCollection()
            .AddHttpContextAccessor()
            .AddSingleton(BuildConfiguration())
            .AddSingleton<ILogger<AuthService>>(NullLogger<AuthService>.Instance)
            .AddScoped<ICurrentUserContext, CurrentUserContext>()
            .AddScoped<AuditActorContext>()
            .AddScoped<IAuditActor>(sp => sp.GetRequiredService<AuditActorContext>())
            .AddScoped<IVerifiedUserScope>(sp => sp.GetRequiredService<AuditActorContext>())
            .AddScoped<IAttemptedUserScope>(sp => sp.GetRequiredService<AuditActorContext>())
            .AddScoped<PensionDbContext>(sp =>
            {
                var actor = sp.GetRequiredService<AuditActorContext>();
                var auditInterceptor = new AuditSaveChangesInterceptor(
                    sp.GetRequiredService<IHttpContextAccessor>(), actor);
                return database.OpenContext(
                    options => new PensionDbContext(options, actor),
                    auditInterceptor);
            })
            .AddScoped<IUnitOfWork, UnitOfWork>()
            .AddScoped<IAuthService, AuthService>()
            .BuildServiceProvider();

        var responses = await Task.WhenAll(Enumerable.Range(0, attempts).Select(async index =>
        {
            await using var scope = provider.CreateAsyncScope();
            var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
            return await auth.LoginAsync(new LoginRequest
            {
                Username = username,
                Password = "wrong-password",
                IPAddress = $"10.0.0.{index + 1}"
            });
        }));

        Assert.All(responses, response => Assert.False(response.IsSuccess));

        await using var check = database.OpenContext();
        var user = await check.Users.AsNoTracking().SingleAsync(u => u.UserID == userId);
        Assert.Equal(attempts, user.FailedLoginAttempts);
        Assert.True(user.IsLocked);
        Assert.NotNull(user.LockedUntil);
        Assert.Equal(userId, user.UpdatedByUserID);

        var histories = await check.LoginHistories.AsNoTracking()
            .Where(h => h.UserID == userId && !h.IsSuccessful)
            .ToListAsync();
        Assert.Equal(attempts, histories.Count);
        Assert.All(histories, history =>
        {
            Assert.Equal(username, history.AttemptedUsername);
            Assert.Equal("كلمة مرور غير صحيحة", history.FailureReason);
        });

        var notifications = await check.Notifications.AsNoTracking()
            .Where(n => n.UserID == adminId && n.Category == NotificationConstants.Categories.Security)
            .ToListAsync();
        var notification = Assert.Single(notifications);
        Assert.Equal(userId, notification.ActorID);

        var auditLogs = await check.AuditLogs.AsNoTracking()
            .Where(log => log.UserID == userId)
            .ToListAsync();
        Assert.Contains(auditLogs, log => log.Action == "Update");
        Assert.Contains(auditLogs, log => log.Action == "Create");
        Assert.All(auditLogs, log => Assert.Equal(userId, log.UserID));
        Assert.False(await check.AuditLogs.AsNoTracking().AnyAsync(log => log.UserID == adminId));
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
}
