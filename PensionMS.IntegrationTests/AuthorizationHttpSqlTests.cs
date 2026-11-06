using PensionMS.Testing;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Microsoft.EntityFrameworkCore;
using Moq;
using OfficeOpenXml;
using PensionMS.API.Controllers;
using PensionMS.API.Middleware;
using PensionMS.API.Security;
using PensionMS.Core.Constants;
using PensionMS.Core.Entities;
using PensionMS.Core.DTOs.Common;
using PensionMS.Core.DTOs.Settlements;
using PensionMS.Core.Interfaces;
using PensionMS.Core.Interfaces.Reporting;
using PensionMS.Core.Reporting;
using PensionMS.Core.Time;
using PensionMS.Infrastructure.Reporting;
using PensionMS.Infrastructure.Reporting.Exporters;
using PensionMS.Infrastructure.Repositories;
using PensionMS.Infrastructure.Services.Reporting;
using PensionMS.Infrastructure.Services.Security;

namespace PensionMS.IntegrationTests;

public class AuthorizationHttpSqlTests(SqlTestDatabase database) : IClassFixture<SqlTestDatabase>
{
    private const string Key = "PensionMS-test-only-signing-key-0123456789";

    [Fact]
    public async Task HttpPipeline_EnforcesBranchScopeAndRejectsDeletedUsersOldToken()
    {
        int branchA, branchB, userA, userB, hqId, missingBranchId, deniedId;
        var settlementIds = new List<(int BatchId, int DecisionId, int ItemId)>();
        await using (var db = database.OpenContext())
        {
            var a = new PensionFundBranch { BranchName = "اختبار أ" };
            var b = new PensionFundBranch { BranchName = "اختبار ب" };
            var role = new Role { RoleName = "HTTP-test" };
            foreach (var code in new[] { "Dashboard.View", "Report.Pension.View", "Settlement.View", "Settlement.Manage" })
                role.RolePermissions.Add(new RolePermission { Permission = new Permission { Code = code } });
            User Make(string name, PensionFundBranch? branch, bool allowed = true) => new()
            { Username = name, FullName = name, PasswordHash = "test", Branch = branch, Role = allowed ? role : null };
            var ua = Make("http-a", a);
            var ub = Make("http-b", b);
            var hq = Make("http-hq", null);
            var missing = Make("http-missing", null);
            var denied = Make("http-denied", a, false);
            db.AddRange(ua, ub, hq, missing, denied);
            var ministry = new MinistryApprovalBatch { ImportedByUser = hq, Status = "Test" };
            db.Add(new RetirementFile { FileNumber = "http-file-a", PensionBranch = a,
                Retiree = new Retiree { FullName = "متقاعد أ", NationalID = "http-a",
                    ApprovalItem = new MinistryApprovalItem { Batch = ministry, FullName = "متقاعد أ", MilitaryNumber = "101" } }, StatusID = FileStatusConstants.Active });
            db.Add(new RetirementFile { FileNumber = "http-file-b", PensionBranch = b,
                Retiree = new Retiree { FullName = "متقاعد ب", NationalID = "http-b",
                    ApprovalItem = new MinistryApprovalItem { Batch = ministry, FullName = "متقاعد ب", MilitaryNumber = "102" } }, StatusID = FileStatusConstants.Active });
            await db.SaveChangesAsync();
            db.UserRoleAssignments.AddRange(
                new UserRoleAssignment { User = ua, Role = role, BranchId = a.PensionBranchID },
                new UserRoleAssignment { User = ub, Role = role, BranchId = b.PensionBranchID },
                new UserRoleAssignment { User = hq, Role = role });
            await db.SaveChangesAsync();
            (branchA, branchB, userA, userB, hqId, missingBranchId, deniedId) =
                (a.PensionBranchID, b.PensionBranchID, ua.UserID, ub.UserID, hq.UserID, missing.UserID, denied.UserID);
            foreach (var status in new[] { BatchStatusConstants.Imported, BatchStatusConstants.Approved })
            {
                var decision = new SettlementDecision { DecisionNumber = "http-" + status, CreatedByUser = hq };
                var rank = new Rank { RankName = "رتبة اختبار " + status, BaseSalary = 500 };
                var item = new SettlementItem { Decision = decision, CurrentRank = rank, ProcessedRank = rank,
                    CreatedByUser = hq, FullName = "اختبار حفظ التسوية",
                    Batch = new SettlementsBatch { BatchNumber = "http-" + status, Status = status,
                        CreatedByUser = hq, TotalAmount = 500, TotalCount = 1 } };
                db.Add(item);
                await db.SaveChangesAsync();
                settlementIds.Add((item.BatchID, decision.DecisionID, item.SettlementItemID));
            }
        }

        var settlements = new Mock<ISettlementService>(MockBehavior.Strict);
        settlements.Setup(s => s.GetDecisionByIdAsync(It.IsAny<int>()))
            .ReturnsAsync((int id) => ApiResponse<SettlementDecisionDto>.Success(new SettlementDecisionDto { DecisionID = id }));
        await using var app = await StartAppAsync(database, settlements.Object);
        using var client = Client(app);

        string Token(int user, int? branch, bool hq = false) => AccessToken(user, branch, hq);
        Task<HttpResponseMessage> Get(string token, string path) => GetAsync(client, token, path);
        async Task<int> Count(string token, string path, string property)
        {
            var data = await DataAsync(client, token, path);
            return data.GetProperty(property).GetInt32();
        }
        var tokenA = Token(userA, branchA);
        Assert.Equal(1, await Count(tokenA, "/api/Dashboard/stats", "totalRetirees"));
        Assert.Equal(1, await Count(Token(userB, branchB), "/api/Dashboard/stats", "totalRetirees"));
        Assert.Equal(2, await Count(Token(hqId, null, true), "/api/Dashboard/stats", "totalRetirees"));
        Assert.Equal(1, await Count(tokenA, "/api/Reports/retirement/file-status", "totalCount"));
        Assert.Equal(1, await Count(Token(hqId, null, true), $"/api/Reports/retirement/file-status?BranchId={branchB}", "totalCount"));
        foreach (var suffix in new[] { "", "/export?format=excel&", "/export?format=pdf&" })
        {
            var path = suffix.Length == 0 ? $"?BranchId={branchB}" : $"{suffix}BranchId={branchB}";
            using var response = await Get(tokenA, "/api/Reports/retirement/file-status" + path);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
        using (var response = await Get(Token(missingBranchId, null), "/api/Dashboard/stats"))
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        using (var response = await Get(Token(deniedId, branchA), "/api/Dashboard/stats"))
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        using (var response = await Get("invalid-token", "/api/Dashboard/stats"))
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        // A permitted operator can read the record, but neither old DELETE route exists.
        foreach (var (batchId, decisionId, _) in settlementIds)
        {
            using (var response = await Get(Token(hqId, null, true), $"/api/settlements/decisions/{decisionId}"))
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            foreach (var path in new[] { $"batches/{batchId}", $"decisions/{decisionId}" })
            {
                using var request = new HttpRequestMessage(HttpMethod.Delete, "/api/settlements/" + path);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(hqId, null, true));
                using var response = await client.SendAsync(request);
                Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
            }
        }
        settlements.Verify(s => s.GetDecisionByIdAsync(It.IsAny<int>()), Times.Exactly(settlementIds.Count));
        settlements.VerifyNoOtherCalls();
        await using (var verify = database.OpenContext())
            foreach (var (batchId, decisionId, itemId) in settlementIds)
            {
                Assert.False((await verify.SettlementDecisions.FindAsync(decisionId))!.IsDeleted);
                Assert.False((await verify.SettlementItems.FindAsync(itemId))!.IsDeleted);
                var batch = (await verify.SettlementsBatches.FindAsync(batchId))!;
                Assert.False(batch.IsDeleted);
                Assert.Equal(1, batch.TotalCount);
                Assert.Equal(500m, batch.TotalAmount);
            }

        await using (var db = database.OpenContext())
        using (var uow = new UnitOfWork(db))
            Assert.True(await new UserService(uow, Mock.Of<INotificationService>(), PensionMS.Testing.TestPensionAccess.All(uow), Mock.Of<IImmutableAuditService>(), new ScopedPermissionResolver(db)).DeleteUserAsync(userA, hqId));
        using (var response = await Get(tokenA, "/api/Dashboard/stats"))
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        await app.StopAsync();
    }

    [Theory]
    [InlineData("future", 150000, 120000)]
    [InlineData("ended", 140000, 0)]
    [InlineData("same-day", 130000, 130000)]
    public async Task FinancialReporting_PreservesRegisteredAndActiveMeaningsAcrossHttpExportsAndScopes(
        string scenario, int registeredAmount, int activeAmount)
    {
        var reportingDatabase = new SqlTestDatabase();
        await reportingDatabase.InitializeAsync();
        try
        {
            int branchA, branchB, actorA, actorB, actorHq, limitedActor, missingBranchActor, financialRankId;
            var day = YemenTime.Today.ToDateTime(TimeOnly.MinValue);
            var registeredAt = DateTime.SpecifyKind(day.AddDays(-2).AddHours(12), DateTimeKind.Utc);
            await using (var db = reportingDatabase.OpenContext())
            {
                var a = new PensionFundBranch { BranchName = "فرع التقرير أ", IsActive = true };
                var b = new PensionFundBranch { BranchName = "فرع التقرير ب", IsActive = true };
                var role = new Role { RoleName = "financial-reporting" };
                foreach (var code in new[] { "Dashboard.View", "Retiree.View", "Report.Pension.View" })
                    role.RolePermissions.Add(new RolePermission { Permission = new Permission { Code = code } });
                var limitedRole = new Role { RoleName = "dashboard-only" };
                limitedRole.RolePermissions.Add(new RolePermission
                    { Permission = role.RolePermissions.Single(p => p.Permission.Code == "Dashboard.View").Permission });
                User Make(string name, PensionFundBranch? branch, Role assignedRole) => new()
                    { Username = name, FullName = name, PasswordHash = "test", Branch = branch, Role = assignedRole };
                var ua = Make("report-a", a, role);
                var ub = Make("report-b", b, role);
                var hq = Make("report-hq", null, role);
                var limited = Make("report-limited", a, limitedRole);
                var missing = Make("report-missing", null, role);
                var ministry = new MinistryApprovalBatch { ImportedByUser = hq, Status = "Test" };
                Retiree Person(string number) => new()
                {
                    FullName = "متقاعد التقرير " + number, NationalID = number, MilitaryNumber = number,
                    ApprovalItem = new MinistryApprovalItem { Batch = ministry, FullName = "متقاعد التقرير " + number,
                        MilitaryNumber = number }
                };
                var retireeA = Person("report-101");
                var empty = Person("report-102");
                var retireeB = Person("report-201");
                var financialRank = new Rank { RankName = "الرتبة المالية المحفوظة", RankLevel = 8, BaseSalary = 120000 };
                var fileRank = new Rank { RankName = "رتبة الملف للتقرير", RankLevel = 9, BaseSalary = 150000 };
                db.AddRange(ua, ub, hq, limited, missing, retireeA, empty, retireeB, financialRank, fileRank);
                await db.SaveChangesAsync();

                // Save in known source order. Registered order deliberately differs from effective-date order.
                var current = new FinancialEntitlement { Retiree = retireeA, Rank = financialRank,
                    Amount = 120000, EffectiveDate = scenario == "ended" ? day.AddDays(-1) : day,
                    EndDate = scenario == "same-day" ? day : null, CreatedAt = registeredAt };
                db.Add(current);
                await db.SaveChangesAsync();
                var latest = new FinancialEntitlement { Retiree = retireeA, Rank = financialRank,
                    Amount = registeredAmount, CreatedAt = registeredAt,
                    EffectiveDate = scenario switch { "future" => day.AddDays(10), "ended" => day.AddDays(-1), _ => day },
                    EndDate = scenario switch { "ended" => day.AddDays(-1), "same-day" => day, _ => null } };
                db.Add(latest);
                await db.SaveChangesAsync();
                Assert.True(latest.EntitlementID > current.EntitlementID);
                db.AddRange(
                    new FinancialEntitlement { Retiree = retireeA, Rank = financialRank, Amount = 200000,
                        EffectiveDate = day.AddDays(20), CreatedAt = registeredAt.AddDays(-1) },
                    new FinancialEntitlement { Retiree = retireeA, Rank = financialRank, Amount = 999999,
                        EffectiveDate = day, CreatedAt = registeredAt.AddDays(1), IsDeleted = true, DeletedAt = DateTime.UtcNow },
                    // A readable historical row with unknown rank is not backfilled by reporting.
                    new FinancialEntitlement { Retiree = retireeB, Amount = 70000,
                        EffectiveDate = day.AddDays(-3), CreatedAt = registeredAt });
                await db.SaveChangesAsync();
                foreach (var (person, branch) in new[] { (retireeA, a), (empty, a), (retireeB, b) })
                    db.Add(new RetirementFile { Retiree = person, Rank = fileRank, PensionBranch = branch,
                        FileNumber = person.NationalID, StatusID = FileStatusConstants.Active });
                db.UserRoleAssignments.AddRange(
                    new UserRoleAssignment { User = ua, Role = role, Branch = a },
                    new UserRoleAssignment { User = ub, Role = role, Branch = b },
                    new UserRoleAssignment { User = hq, Role = role },
                    new UserRoleAssignment { User = limited, Role = limitedRole, Branch = a });
                await db.SaveChangesAsync();
                (branchA, branchB, actorA, actorB, actorHq, limitedActor, missingBranchActor, financialRankId) =
                    (a.PensionBranchID, b.PensionBranchID, ua.UserID, ub.UserID, hq.UserID, limited.UserID, missing.UserID, financialRank.RankID);
            }

            await using var app = await StartAppAsync(reportingDatabase, Mock.Of<ISettlementService>());
            using var client = Client(app);
            const string report = "/api/Reports/retirement/active-retirees";
            var tokenA = AccessToken(actorA, branchA);
            var tokenB = AccessToken(actorB, branchB);
            var tokenHq = AccessToken(actorHq, null, true);
            var initialProof = await ReportingProofAsync(reportingDatabase);
            var initial = await DataAsync(client, tokenA, report);
            Assert.Equal(registeredAmount, initial.GetProperty("items").EnumerateArray()
                .Single(row => row.GetProperty("nationalID").GetString() == "report-101").GetProperty("monthlyPension").GetDecimal());
            Assert.Equal(initialProof, await ReportingProofAsync(reportingDatabase));
            await using (var db = reportingDatabase.OpenContext())
            {
                (await db.Ranks.FindAsync(financialRankId))!.BaseSalary = 999999;
                await db.SaveChangesAsync();
            }
            var proof = await ReportingProofAsync(reportingDatabase);

            foreach (var (token, amounts, activeCount, activeTotal) in new[]
            {
                (tokenA, new Dictionary<string, decimal> { ["report-101"] = registeredAmount, ["report-102"] = 0 }, activeAmount == 0 ? 0 : 1, (decimal)activeAmount),
                (tokenB, new Dictionary<string, decimal> { ["report-201"] = 70000 }, 1, 70000m),
                (tokenHq, new Dictionary<string, decimal> { ["report-101"] = registeredAmount, ["report-102"] = 0, ["report-201"] = 70000 }, activeAmount == 0 ? 1 : 2, activeAmount + 70000m)
            })
            {
                var rows = await DataAsync(client, token, report);
                Assert.Equal(amounts.Count, rows.GetProperty("totalCount").GetInt32());
                var actual = rows.GetProperty("items").EnumerateArray().ToDictionary(
                    row => row.GetProperty("nationalID").GetString()!, row => row.GetProperty("monthlyPension").GetDecimal());
                Assert.Equal(amounts.OrderBy(p => p.Key), actual.OrderBy(p => p.Key));
                Assert.All(rows.GetProperty("items").EnumerateArray(), row =>
                    Assert.Equal("رتبة الملف للتقرير", row.GetProperty("rankName").GetString()));
                var page = await DataAsync(client, token, report + "?PageSize=1");
                Assert.Single(page.GetProperty("items").EnumerateArray());
                Assert.Equal(amounts.Count, page.GetProperty("totalCount").GetInt32());
                var summary = await DataAsync(client, token, report + "/summary?PageSize=1&PageNumber=2");
                Assert.Equal(amounts.Count, summary.GetProperty("totalCount").GetInt32());
                Assert.Equal(amounts.Values.Sum(), summary.GetProperty("totalPension").GetDecimal());

                using (var excel = await GetAsync(client, token, report + "/export?format=excel&PageSize=1"))
                {
                    Assert.Equal(HttpStatusCode.OK, excel.StatusCode);
                    Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", excel.Content.Headers.ContentType?.MediaType);
                    using var package = new ExcelPackage(new MemoryStream(await excel.Content.ReadAsByteArrayAsync()));
                    var sheet = package.Workbook.Worksheets.Single();
                    // The shared template inserts its letterhead above the table.
                    var headerRow = Assert.Single(Enumerable.Range(1, sheet.Dimension.End.Row)
                        .Where(row => sheet.Cells[row, 6].Text == "المعاش الشهري"));
                    var dataRows = Enumerable.Range(headerRow + 1, sheet.Dimension.End.Row - headerRow)
                        .Where(row => !string.IsNullOrEmpty(sheet.Cells[row, 2].Text)).ToArray();
                    Assert.All(dataRows, row => Assert.IsType<double>(sheet.Cells[row, 6].Value));
                    var exported = dataRows
                        .ToDictionary(row => sheet.Cells[row, 2].Text, row => sheet.Cells[row, 6].GetValue<decimal>());
                    Assert.Equal(amounts.OrderBy(p => p.Key), exported.OrderBy(p => p.Key));
                }
                var stats = await DataAsync(client, token, "/api/Dashboard/stats");
                Assert.Equal(activeCount, stats.GetProperty("activeEntitlementsCount").GetInt32());
                Assert.Equal(amounts.Count, stats.GetProperty("totalRetirees").GetInt32());
                var cached = await DataAsync(client, token, "/api/Dashboard/stats");
                Assert.Equal(stats.GetRawText(), cached.GetRawText());
                var pensionStats = await DataAsync(client, token, "/api/Dashboard/pension-statistics");
                Assert.Equal(activeTotal, pensionStats.GetProperty("totalMonthlyAmount").GetDecimal());
            }

            var filtered = await DataAsync(client, tokenHq, report + $"/summary?BranchId={branchB}");
            Assert.Equal(1, filtered.GetProperty("totalCount").GetInt32());
            Assert.Equal(70000m, filtered.GetProperty("totalPension").GetDecimal());
            foreach (var path in new[] { report, report + "/summary", report + "/export?format=excel", report + "/export?format=pdf" })
            {
                using var foreign = await GetAsync(client, tokenA, path + (path.Contains('?') ? "&" : "?") + $"BranchId={branchB}");
                Assert.Equal(HttpStatusCode.Forbidden, foreign.StatusCode);
                using var denied = await GetAsync(client, AccessToken(limitedActor, branchA), path);
                Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
                using var missing = await GetAsync(client, AccessToken(missingBranchActor, null), path);
                Assert.Equal(HttpStatusCode.Forbidden, missing.StatusCode);
            }
            using (var denied = await GetAsync(client, AccessToken(limitedActor, branchA), "/api/Dashboard/pension-statistics"))
                Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            using (var missing = await GetAsync(client, AccessToken(missingBranchActor, null), "/api/Dashboard/pension-statistics"))
                Assert.Equal(HttpStatusCode.Forbidden, missing.StatusCode);
            Assert.Equal(proof, await ReportingProofAsync(reportingDatabase));
            await app.StopAsync();
        }
        finally { await reportingDatabase.DisposeAsync(); }
    }

    private static async Task<string> ReportingProofAsync(SqlTestDatabase database)
    {
        await using var db = database.OpenContext();
        return JsonSerializer.Serialize(new
        {
            Financial = await db.FinancialEntitlements.IgnoreQueryFilters().AsNoTracking().OrderBy(e => e.EntitlementID)
                .Select(e => new { e.EntitlementID, e.RetireeID, e.RankID, e.Amount, e.EffectiveDate, e.EndDate, e.CreatedAt, e.IsDeleted, e.RowVersion }).ToListAsync(),
            Files = await db.RetirementFiles.AsNoTracking().OrderBy(f => f.FileID)
                .Select(f => new { f.FileID, f.RankID, f.StatusID, f.ReviewStatus, f.LastReviewedFileState, f.RowVersion }).ToListAsync(),
            Reviews = await db.FileReviewItems.CountAsync(), Holds = await db.PensionSuspensions.CountAsync(),
            Audit = await db.AuditLogs.CountAsync(), ImmutableAudit = await db.ImmutableAuditLogs.CountAsync(),
            Notifications = await db.Notifications.CountAsync(), Outbox = await db.NotificationOutbox.CountAsync()
        });
    }

    private static async Task<WebApplication> StartAppAsync(SqlTestDatabase database, ISettlementService settlements)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0));
        builder.Services.AddScoped(_ => database.OpenContext());
        builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();
        builder.Services.AddScoped<IAccessiblePensionRepository, AccessiblePensionRepository>();
        builder.Services.AddSingleton(Mock.Of<INotificationService>());
        builder.Services.AddSingleton(Mock.Of<IImmutableAuditService>());
        builder.Services.AddScoped<IUserService, UserService>();
        builder.Services.AddScoped<IScopedPermissionResolver, ScopedPermissionResolver>();
        builder.Services.AddSingleton<IAuthorizationHandler, PermissionHandler>();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<ICurrentUserContext, CurrentUserContext>();
        builder.Services.AddMemoryCache();
        builder.Services.AddScoped<IDashboardService, DashboardService>();
        builder.Services.AddSingleton(Mock.Of<IMissingDocumentService>());
        builder.Services.AddSingleton(settlements);
        builder.Services.AddScoped<IReportService, ReportService>();
        builder.Services.AddScoped<IReportDataService, ReportDataService>();
        builder.Services.AddSingleton<IReportRegistry, ReportRegistry>();
        builder.Services.AddSingleton<ExcelReportTemplate>();
        builder.Services.AddSingleton<ExcelReportExporter>();
        builder.Services.AddSingleton<PdfReportExporter>();
        builder.Services.AddControllers().AddApplicationPart(typeof(DashboardController).Assembly);
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true, ValidIssuer = "test", ValidateAudience = true, ValidAudience = "test",
                ValidateIssuerSigningKey = true, IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Key)),
                ValidateLifetime = true, ClockSkew = TimeSpan.Zero
            };
            options.Events = new JwtBearerEvents { OnTokenValidated = ActiveUserValidation.ValidateAsync };
        });
        builder.Services.AddAuthorization(options =>
        {
            foreach (var code in new[] { "Dashboard.View", "Retiree.View", "Report.Pension.View", "Settlement.View", "Settlement.Manage" })
                options.AddPolicy(code, p => p.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(code)));
        });
        var app = builder.Build();
        app.UseMiddleware<ExceptionHandlingMiddleware>();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        try
        {
            await app.StartAsync();
            return app;
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
    }

    private static HttpClient Client(WebApplication app) => new() { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>()
        .Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };

    private static string AccessToken(int user, int? branch, bool hq = false) => new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            "test", "test", new[] { new Claim(ClaimTypes.NameIdentifier, user.ToString()),
                new Claim("BranchId", branch?.ToString() ?? ""), new Claim("IsHQ", hq.ToString()) },
            expires: DateTime.UtcNow.AddMinutes(10), signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Key)), SecurityAlgorithms.HmacSha256)));

    private static async Task<HttpResponseMessage> GetAsync(HttpClient client, string token, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request);
    }

    private static async Task<JsonElement> DataAsync(HttpClient client, string token, string path)
    {
        using var response = await GetAsync(client, token, path);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path}: {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("data").Clone();
    }
}
