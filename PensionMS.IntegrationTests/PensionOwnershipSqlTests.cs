using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using PensionMS.Core.Constants;
using PensionMS.Core.DTOs.Retirees;
using PensionMS.Core.Entities;
using PensionMS.Core.DTOs.Financial;
using PensionMS.Core.Entities.Lookups;
using PensionMS.Core.Entities.Pension.Files;
using PensionMS.Core.Entities.Security;
using PensionMS.Core.Exceptions;
using PensionMS.Core.Interfaces;
using PensionMS.Core.Security;
using PensionMS.Core.Time;
using PensionMS.Infrastructure.Repositories;
using PensionMS.Infrastructure.Services.Pension.Beneficiaries;
using PensionMS.Infrastructure.Services.Pension.Entitlements;

namespace PensionMS.IntegrationTests;

public class PensionOwnershipSqlTests(SqlTestDatabase database) : IClassFixture<SqlTestDatabase>
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FileOpening_TracksProfileWithoutSavingAndHonorsOuterCommitOrRollback(bool commit)
    {
        await using var db = database.OpenContext();
        var retiree = new Retiree
        {
            FullName = "قبل التهيئة", NationalID = "opening-" + commit, IsAlive = true,
            ApprovalItem = new MinistryApprovalItem
            {
                FullName = "قبل التهيئة",
                Batch = new MinistryApprovalBatch { ImportedByUser = new User
                    { Username = "opening-" + commit, FullName = "اختبار", PasswordHash = "test" }, Status = "Test" }
            }
        };
        db.Add(retiree);
        await db.SaveChangesAsync();
        var id = retiree.RetireeID;
        var userId = retiree.ApprovalItem.Batch.ImportedByUserID;
        db.ChangeTracker.Clear();
        using var unit = new UnitOfWork(db);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new RetireeService(unit, Mock.Of<IFileStorageService>(), Mock.Of<IDocumentService>(),
            Mock.Of<IMissingDocumentService>(), NullLogger<RetireeService>.Instance,
            cache, Access(unit, PermissionScope.All));
        await unit.BeginTransactionAsync();
        var result = await service.StageFileOpeningAsync(id, new UpdateRetireeDto
        {
            FullName = "بعد التهيئة", BirthDate = new DateOnly(1950, 2, 3),
            HealthStatusID = HealthStatusConstants.Deceased
        }, false, new DateOnly(2024, 3, 4), userId);
        Assert.True(result.IsSuccess, result.Message);
        await using (var beforeSave = database.OpenContext())
            Assert.Equal("قبل التهيئة", (await beforeSave.Retirees.FindAsync(id))!.FullName);
        await unit.SaveChangesAsync();
        if (commit) await unit.CommitAsync();
        else await unit.RollbackAsync();
        await using var verified = database.OpenContext();
        var saved = (await verified.Retirees.FindAsync(id))!;
        Assert.Equal(commit ? "بعد التهيئة" : "قبل التهيئة", saved.FullName);
        Assert.Equal(!commit, saved.IsAlive);
        Assert.Equal(commit ? new DateOnly(2024, 3, 4) : (DateOnly?)null, saved.DeathDate);
        Assert.Equal(commit ? new DateOnly(1950, 2, 3) : (DateOnly?)null, saved.BirthDate);
        Assert.Equal(commit ? userId : (int?)null, saved.UpdatedByUserID);
        Assert.Equal("opening-" + commit, saved.NationalID);
    }

    [Fact]
    public async Task FileOpening_CannotResetLifeAfterSoftDeletionOfPreviousFile()
    {
        await using var db = database.OpenContext();
        var (file, _, actor) = await SeedAsync(db, "opening-deleted");
        file.IsDeleted = true;
        await db.SaveChangesAsync();
        var id = file.RetireeID;
        db.ChangeTracker.Clear();
        Assert.False(await db.RetirementFiles.AnyAsync(f => f.FileID == file.FileID));
        using var unit = new UnitOfWork(db);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new RetireeService(unit, Mock.Of<IFileStorageService>(), Mock.Of<IDocumentService>(),
            Mock.Of<IMissingDocumentService>(), NullLogger<RetireeService>.Instance,
            cache, Access(unit, PermissionScope.All));
        await unit.BeginTransactionAsync();
        var result = await service.StageFileOpeningAsync(id, new UpdateRetireeDto(), false,
            new DateOnly(2024, 3, 4), actor.UserID);
        Assert.False(result.IsSuccess);
        await unit.RollbackAsync();
        Assert.True((await db.Retirees.FindAsync(id))!.IsAlive);
    }

    [Fact]
    public async Task Rollout_PreviewsByDefault_AndOnlyCreatesReviewedOrLegacyLocalAssignments()
    {
        await using var db = database.OpenContext();
        var role = new Role { RoleName = "rollout-admin" };
        role.RolePermissions.Add(new RolePermission
        {
            Permission = await db.Permissions.SingleAsync(p => p.Code == "System.ManageUsers")
        });
        var branch = new PensionFundBranch { BranchName = "فرع التسوية" };
        User Make(string name, bool local) => new()
        {
            Username = name, FullName = name, PasswordHash = "test", Role = role, Branch = local ? branch : null
        };
        var central = Make("rollout-central", false);
        var legacy = Make("rollout-local", true);
        var revoked = Make("rollout-revoked", true);
        var missing = Make("rollout-missing", false);
        db.AddRange(central, legacy, revoked, missing);
        db.UserRoleAssignments.Add(new UserRoleAssignment { User = revoked, Role = role, Branch = branch, IsActive = false });
        await db.SaveChangesAsync();
        var before = await db.UserRoleAssignments.CountAsync();
        var script = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "scripts", "branch-access-rollout.sql"));
        await db.Database.ExecuteSqlRawAsync(script);
        Assert.Equal(before, await db.UserRoleAssignments.CountAsync());

        var apply = script.Replace("DECLARE @Apply bit = 0;", "DECLARE @Apply bit = 1;")
            .Replace("DECLARE @CentralUsers TABLE (UserId int PRIMARY KEY);",
                $"DECLARE @CentralUsers TABLE (UserId int PRIMARY KEY); INSERT @CentralUsers VALUES ({central.UserID});");
        await db.Database.ExecuteSqlRawAsync(apply);
        await db.Database.ExecuteSqlRawAsync(apply); // A retry must not duplicate or resurrect grants.
        var resolver = new PensionMS.Infrastructure.Services.Security.ScopedPermissionResolver(db);
        Assert.True((await resolver.GetAllowedScopeAsync(central.UserID, "System.ManageUsers")).AllBranches);
        Assert.Equal(new[] { branch.PensionBranchID }, (await resolver.GetAllowedScopeAsync(legacy.UserID, "System.ManageUsers")).BranchIds);
        Assert.True((await resolver.GetAllowedScopeAsync(revoked.UserID, "System.ManageUsers")).IsDenied);
        Assert.True((await resolver.GetAllowedScopeAsync(missing.UserID, "System.ManageUsers")).IsDenied);
        Assert.Equal(before + 2, await db.UserRoleAssignments.CountAsync());
        Assert.False(await resolver.HasPermissionAsync(central.UserID, PermissionConstants.FileTransfer));
    }

    [Fact]
    public async Task GlobalRegistry_RemainsVisible_WhileForeignFileAndFinancialDetailsAreHidden()
    {
        await using var db = database.OpenContext();
        var (file, otherBranch, _) = await SeedAsync(db, "registry");
        db.ChangeTracker.Clear(); // A tracked navigation must not make the assertion pass accidentally.
        using var unit = new UnitOfWork(db);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var access = Access(unit, PermissionScope.Restricted([otherBranch.PensionBranchID]));
        var service = new RetireeService(unit, Mock.Of<IFileStorageService>(), Mock.Of<IDocumentService>(),
            Mock.Of<IMissingDocumentService>(), NullLogger<RetireeService>.Instance, cache, access);

        Assert.True((await service.GetByIdAsync(file.RetireeID)).IsSuccess);
        var row = Assert.Single((await service.GetAllAsync(1, 50, "registry")).Data!.Items);
        Assert.Equal(file.RetireeID, row.RetireeID);
        Assert.Equal(0, row.FileCount);
        Assert.Null(row.FileID);
        var statement = (await service.GetStatementAsync(file.RetireeID)).Data!;
        Assert.Equal(file.RetireeID, statement.Retiree.RetireeID);
        Assert.Empty(statement.RetirementFiles);
        Assert.Empty(statement.ApprovalItems);
        Assert.Empty(statement.Settlements);
        Assert.Empty(statement.Entitlements);
        await Assert.ThrowsAsync<BranchScopeAccessException>(() => service.UpdateAsync(file.RetireeID,
            new PensionMS.Core.DTOs.Retirees.UpdateRetireeDto { FullName = "تعديل غير مسموح" }, 1));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task StatementAndFinancialReads_AgreeWithoutPricingWritingOrLeakingScope(int scenario)
    {
        await using var db = database.OpenContext();
        var (file, other, _) = await SeedAsync(db, "statement-" + scenario);
        var savedRank = new Rank { RankName = "رتبة الأثر " + scenario, RankLevel = 1, BaseSalary = 120 };
        db.Add(savedRank);
        await db.SaveChangesAsync();
        var day = YemenTime.TodayDateTime;
        var rows = new List<FinancialEntitlement>();
        if (scenario < 2)
        {
            rows.Add(new() { RetireeID = file.RetireeID, Amount = 17, EffectiveDate = day.AddDays(-20),
                EndDate = day.AddDays(-10) });
            rows.Add(new() { RetireeID = file.RetireeID, Rank = savedRank, Amount = 90,
                EffectiveDate = day.AddDays(-2), EndDate = day.AddDays(3) });
            rows.Add(new() { RetireeID = file.RetireeID, Rank = savedRank, Amount = 120,
                EffectiveDate = day.AddDays(-2), EndDate = day.AddDays(scenario == 0 ? 2 : -1) });
            // Save in application order; identity is the existing same-day tie-breaker.
            foreach (var row in rows)
            {
                db.FinancialEntitlements.Add(row);
                await db.SaveChangesAsync();
            }
        }
        if (scenario < 3)
        {
            var future = new FinancialEntitlement { RetireeID = file.RetireeID, Rank = savedRank,
                Amount = 140, EffectiveDate = day.AddDays(1) };
            db.FinancialEntitlements.Add(future);
            await db.SaveChangesAsync();
            rows.Add(future);
        }
        savedRank.BaseSalary = 999999;
        await db.SaveChangesAsync();
        var expected = rows.Select(e => (e.EntitlementID, e.RankID, e.Amount, e.EffectiveDate, e.EndDate)).ToArray();
        db.ChangeTracker.Clear();
        using var unit = new UnitOfWork(db);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var access = Access(unit, PermissionScope.Restricted([file.PensionBranchID]));
        var retirees = new RetireeService(unit, Mock.Of<IFileStorageService>(), Mock.Of<IDocumentService>(),
            Mock.Of<IMissingDocumentService>(), NullLogger<RetireeService>.Instance, cache, access);
        var financial = new FinancialEntitlementService(unit, Mock.Of<INotificationService>(),
            Mock.Of<IImmutableAuditService>(), access);

        var statement = (await retirees.GetStatementAsync(file.RetireeID)).Data!;
        var history = (await financial.GetByRetireeIdAsync(file.RetireeID)).Data!;
        var search = (await financial.SearchAsync(file.Retiree.FullName)).Data!;
        Assert.Equal(history.Select(e => e.EntitlementID), statement.Entitlements.Select(e => e.EntitlementID));
        Assert.Equal(expected.Length, history.Count);
        foreach (var summary in statement.Entitlements)
        {
            var detail = (await financial.GetByIdAsync(summary.EntitlementID)).Data!;
            var listed = history.Single(e => e.EntitlementID == summary.EntitlementID);
            var found = search.Single(e => e.EntitlementID == summary.EntitlementID);
            var facts = (summary.RankName, summary.Amount, summary.EffectiveDate, summary.EndDate, summary.IsActive, summary.Status);
            Assert.Equal(facts, (detail.RankName, detail.Amount, detail.EffectiveDate, detail.EndDate, detail.IsActive, detail.Status));
            Assert.Equal(facts, (listed.RankName, listed.Amount, listed.EffectiveDate, listed.EndDate, listed.IsActive, listed.Status));
            Assert.Equal(facts, (found.RankName, found.Amount, found.EffectiveDate, found.EndDate, found.IsActive, found.Status));
            Assert.Equal(detail.RankID.HasValue ? savedRank.RankName : null, summary.RankName);
            Assert.Equal(expected.Single(e => e.EntitlementID == detail.EntitlementID).Amount, detail.Amount);
        }
        var active = (await financial.GetActiveByRetireeIdAsync(file.RetireeID, YemenTime.Today)).Data;
        if (scenario == 0)
        {
            Assert.Equal(rows[2].EntitlementID, active!.Entitlement!.EntitlementID);
            Assert.Equal(120, active.Entitlement.Amount);
            Assert.Equal("ساري", Assert.Single(statement.Entitlements.Where(e => e.IsActive)).Status);
        }
        else
        {
            Assert.Null(active!.Entitlement);
            Assert.DoesNotContain(statement.Entitlements, e => e.IsActive);
        }
        if (scenario == 1)
            Assert.Equal("منتهٍ", statement.Entitlements.Single(e => e.EntitlementID == rows[2].EntitlementID).Status);
        if (scenario < 3)
            Assert.Equal("مستقبلي", statement.Entitlements.First().Status);

        Assert.DoesNotContain(db.ChangeTracker.Entries(), e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted);
        await using var verified = database.OpenContext();
        var persisted = await verified.FinancialEntitlements.Where(e => e.RetireeID == file.RetireeID)
            .OrderBy(e => e.EntitlementID).ToListAsync();
        Assert.Equal(expected, persisted.Select(e => (e.EntitlementID, e.RankID, e.Amount, e.EffectiveDate, e.EndDate)));

        var foreignAccess = Access(unit, PermissionScope.Restricted([other.PensionBranchID]));
        var foreignRetirees = new RetireeService(unit, Mock.Of<IFileStorageService>(), Mock.Of<IDocumentService>(),
            Mock.Of<IMissingDocumentService>(), NullLogger<RetireeService>.Instance, cache, foreignAccess);
        var foreignFinancial = new FinancialEntitlementService(unit, Mock.Of<INotificationService>(),
            Mock.Of<IImmutableAuditService>(), foreignAccess);
        Assert.Empty((await foreignRetirees.GetStatementAsync(file.RetireeID)).Data!.Entitlements);
        Assert.Empty((await foreignFinancial.GetByRetireeIdAsync(file.RetireeID)).Data!);
        Assert.Empty((await foreignFinancial.SearchAsync(file.Retiree.FullName)).Data!);
        Assert.Equal(FinancialEntitlementSelectionState.None,
            (await foreignFinancial.GetActiveByRetireeIdAsync(file.RetireeID, YemenTime.Today)).Data!.State);
        if (rows.Count > 0) Assert.False((await foreignFinancial.GetByIdAsync(rows[0].EntitlementID)).IsSuccess);
    }

    private static IAccessiblePensionRepository Access(IUnitOfWork unit, PermissionScope scope)
    {
        var access = new Mock<IAccessiblePensionRepository>();
        access.Setup(a => a.ForCurrentOperationAsync())
            .ReturnsAsync(new PensionDataQuery(unit, scope));
        access.Setup(a => a.ForPermissionAsync("File.Create"))
            .ReturnsAsync(new PensionDataQuery(unit, scope));
        return access.Object;
    }

    private static async Task<(RetirementFile File, PensionFundBranch Other, User Actor)> SeedAsync(
        PensionMS.Infrastructure.Data.PensionDbContext db, string suffix)
    {
        var actor = new User { Username = suffix, FullName = "مستخدم اختبار", PasswordHash = "test" };
        var other = new PensionFundBranch { BranchName = "فرع آخر", IsActive = true };
        var file = new RetirementFile
        {
            FileNumber = suffix, StatusID = FileStatusConstants.New,
            PensionBranch = new PensionFundBranch { BranchName = "فرع المصدر", IsActive = true },
            Retiree = new Retiree
            {
                FullName = suffix, NationalID = suffix,
                ApprovalItem = new MinistryApprovalItem
                {
                    FullName = suffix, Salary = 90000,
                    Batch = new MinistryApprovalBatch { ImportedByUser = actor, Status = "Test" }
                }
            }
        };
        db.AddRange(file, other);
        await db.SaveChangesAsync();
        return (file, other, actor);
    }
}
