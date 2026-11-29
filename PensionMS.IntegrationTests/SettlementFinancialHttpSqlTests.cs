using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using PensionMS.API.Controllers;
using PensionMS.API.Interceptors;
using PensionMS.API.Middleware;
using PensionMS.API.Security;
using PensionMS.Core.Entities;
using PensionMS.Core.Interfaces;
using PensionMS.Infrastructure.Data;
using PensionMS.Infrastructure.Repositories;
using PensionMS.Infrastructure.Services.Pension.MinistryApproval;
using PensionMS.Infrastructure.Services.Security;
using PensionMS.Infrastructure.Reporting.Exporters;

namespace PensionMS.IntegrationTests;

public partial class SettlementReferralPreservationSqlTests
{
    [Fact]
    public async Task Http_RealWriter_PreservesOperationPermissionsAndBranchScope_AndExecutesBeforeFile()
    {
        var manual = await SeedAsync("manual");
        var automatic = await SeedAsync("individual");
        var foreign = await SeedAsync("manual");
        int branchId;
        int foreignApprovalId;
        await using (var db = database.OpenContext())
        {
            branchId = (await db.RetirementFiles.SingleAsync(f => f.RetireeID == manual.RetireeId)).PensionBranchID;
            async Task Grant(int actor, string code)
            {
                var permission = await db.Permissions.FirstOrDefaultAsync(p => p.Code == code) ?? new Permission { Code = code };
                var role = new Role { RoleName = code + Guid.NewGuid().ToString("N") };
                role.RolePermissions.Add(new RolePermission { Permission = permission });
                db.UserRoleAssignments.Add(new UserRoleAssignment { UserId = actor, Role = role, BranchId = branchId });
            }
            await Grant(manual.ActorId, "Settlement.Manage");
            await Grant(automatic.ActorId, "Ministry.Manage");
            var otherReferral = new MinistryApprovalItem { MilitaryNumber = foreign.Number, FullName = "إحالة خارج النطاق",
                RankID = foreign.OriginalRankId, RetirementDate = new DateOnly(2020, 1, 1),
                Batch = new MinistryApprovalBatch { ImportedByUserID = automatic.ActorId } };
            db.Add(otherReferral);
            await db.SaveChangesAsync();
            foreignApprovalId = otherReferral.ApprovalItemID;
        }
        const string key = "PensionMS-s1-test-only-signing-key-0123456789";
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<ICurrentUserContext, CurrentUserContext>();
        builder.Services.AddScoped<AuditActorContext>();
        builder.Services.AddScoped<IAuditActor>(sp => sp.GetRequiredService<AuditActorContext>());
        builder.Services.AddScoped<IVerifiedUserScope>(sp => sp.GetRequiredService<AuditActorContext>());
        builder.Services.AddScoped<IAttemptedUserScope>(sp => sp.GetRequiredService<AuditActorContext>());
        builder.Services.AddScoped(sp => database.OpenContext(options => new PensionDbContext(options,
            sp.GetRequiredService<IAuditActor>()),
            new AuditSaveChangesInterceptor(sp.GetRequiredService<IHttpContextAccessor>(), sp.GetRequiredService<IAuditActor>())));
        builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();
        builder.Services.AddScoped<IScopedPermissionResolver, ScopedPermissionResolver>();
        builder.Services.AddSingleton(Moq.Mock.Of<INotificationService>());
        builder.Services.AddSingleton(Moq.Mock.Of<IImmutableAuditService>());
        builder.Services.AddScoped<IUserService, UserService>();
        builder.Services.AddScoped<IAccessiblePensionRepository, AccessiblePensionRepository>();
        builder.Services.AddSingleton<IAuthorizationHandler, PermissionHandler>();
        builder.Services.AddScoped<ISettlementService>(sp => Service(sp.GetRequiredService<IUnitOfWork>(),
            sp.GetRequiredService<PensionDbContext>(), sp.GetRequiredService<IAccessiblePensionRepository>()));
        builder.Services.AddScoped<IMinistryApprovalService>(sp => new MinistryApprovalService(sp.GetRequiredService<IUnitOfWork>(),
            Notifications(sp.GetRequiredService<IUnitOfWork>()), new ExcelReportExporter(new ExcelReportTemplate()),
            new PdfReportExporter(), sp.GetRequiredService<ISettlementService>(), sp.GetRequiredService<IAccessiblePensionRepository>()));
        builder.Services.AddControllers().AddApplicationPart(typeof(SettlementsController).Assembly);
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true, ValidIssuer = "test", ValidateAudience = true, ValidAudience = "test",
                ValidateIssuerSigningKey = true, IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)),
                ValidateLifetime = true, ClockSkew = TimeSpan.Zero
            };
            options.Events = new JwtBearerEvents { OnTokenValidated = ActiveUserValidation.ValidateAsync };
        });
        builder.Services.AddAuthorization(options =>
        {
            foreach (var code in new[] { "Ministry.Manage", "Settlement.Manage" })
                options.AddPolicy(code, p => p.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(code)));
        });
        await using var app = builder.Build();
        app.UseMiddleware<ExceptionHandlingMiddleware>();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
        async Task<HttpStatusCode> Post(int actor, string path, object body)
        {
            var token = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken("test", "test",
                [new Claim(ClaimTypes.NameIdentifier, actor.ToString()), new Claim("IsHQ", "true"), new Claim("BranchId", branchId.ToString())],
                expires: DateTime.UtcNow.AddMinutes(10), signingCredentials: new SigningCredentials(
                    new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256)));
            using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request);
            Assert.True(response.StatusCode != HttpStatusCode.InternalServerError, await response.Content.ReadAsStringAsync());
            Assert.True(response.StatusCode != HttpStatusCode.BadRequest, await response.Content.ReadAsStringAsync());
            return response.StatusCode;
        }
        const string execute = "/api/settlements/items/execute";
        Assert.Equal(HttpStatusCode.Forbidden, await Post(automatic.ActorId, execute,
            new { settlementItemID = manual.ItemId, retireeID = manual.RetireeId }));
        Assert.Equal(HttpStatusCode.Forbidden, await Post(manual.ActorId, execute,
            new { settlementItemID = foreign.ItemId, retireeID = foreign.RetireeId }));
        Assert.Equal(HttpStatusCode.Forbidden, await Post(automatic.ActorId,
            $"/api/ministry-approvals/items/{foreignApprovalId}/process", new { }));
        Assert.Equal(HttpStatusCode.Forbidden, await Post(manual.ActorId,
            $"/api/ministry-approvals/items/{automatic.ApprovalId}/process", new { }));
        Assert.Equal(HttpStatusCode.OK, await Post(automatic.ActorId,
            $"/api/ministry-approvals/items/{automatic.ApprovalId}/process", new { }));
        // Manual settlement execution retains its existing central-scope requirement.
        Assert.Equal(HttpStatusCode.Forbidden, await Post(manual.ActorId, execute,
            new { settlementItemID = manual.ItemId, retireeID = manual.RetireeId }));
        await using (var db = database.OpenContext())
        {
            var roleId = await db.UserRoleAssignments.Where(a => a.UserId == manual.ActorId).Select(a => a.RoleId).SingleAsync();
            db.UserRoleAssignments.Add(new UserRoleAssignment { UserId = manual.ActorId, RoleId = roleId });
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.OK, await Post(manual.ActorId, execute,
            new { settlementItemID = manual.ItemId, retireeID = manual.RetireeId }));
        Assert.Equal(HttpStatusCode.NotFound, await Post(manual.ActorId, "/api/financial-entitlements",
            new { retireeID = manual.RetireeId, amount = 1, effectiveDate = "2026-01-01" }));
        await using var verify = database.OpenContext();
        var auto = await verify.SettlementItems.SingleAsync(s => s.SettlementItemID == automatic.ItemId);
        Assert.NotNull(auto.FinancialEntitlementID);
        Assert.False(await verify.RetirementFiles.AnyAsync(f => f.RetireeID == auto.RetireeID));
        var rejected = await verify.SettlementItems.FindAsync(foreign.ItemId);
        Assert.Null(rejected!.ExecutedAt);
        Assert.Null(rejected.FinancialEntitlementID);
        Assert.Equal(1, await verify.FinancialEntitlements.CountAsync(e => e.RetireeID == foreign.RetireeId));
        await app.StopAsync();
    }
}
