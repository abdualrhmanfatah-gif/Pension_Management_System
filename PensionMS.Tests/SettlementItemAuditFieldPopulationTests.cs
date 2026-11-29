using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Lookups;
using PensionMS.Core.Entities.Settlements;
using PensionMS.Core.Interfaces;
using PensionMS.Infrastructure.Data;
using PensionMS.Infrastructure.Services.Security;
using Xunit;

namespace PensionMS.Tests;

/// <summary>
/// Contract of audit-field population for SettlementItem after it derives from
/// AuditableEntity. Restore is intentionally not tested in this phase.
/// </summary>
public class SettlementItemAuditFieldPopulationTests : IDisposable
{
    private readonly string _databaseName = $"PensionMS_SettlementAudit_{Guid.NewGuid():N}";
    private readonly DbContextOptions<PensionDbContext> _options;
    private readonly FakeUserContext _user = new(7);
    private readonly int _batchId;
    private readonly int _currentRankId;
    private readonly int _processedRankId;

    public SettlementItemAuditFieldPopulationTests()
    {
        _options = new DbContextOptionsBuilder<PensionDbContext>()
            .UseSqlServer($"Server=localhost\\SQLEXPRESS;Database={_databaseName};Trusted_Connection=True;TrustServerCertificate=True")
            .Options;

        using (var context = CreateContext(new FakeUserContext(0)))
        {
            context.Database.EnsureCreated();
            context.Database.ExecuteSqlRaw(@"
SET IDENTITY_INSERT Users ON;
INSERT INTO Users (UserID, FullName, Username, PasswordHash, IsActive, IsLocked, MustChangePassword, IsDeleted, FailedLoginAttempts, CreatedAt)
VALUES (7, N'Test 7', N'test7', N'hash', 1, 0, 0, 0, 0, GETUTCDATE());
INSERT INTO Users (UserID, FullName, Username, PasswordHash, IsActive, IsLocked, MustChangePassword, IsDeleted, FailedLoginAttempts, CreatedAt)
VALUES (9, N'Test 9', N'test9', N'hash', 1, 0, 0, 0, 0, GETUTCDATE());
INSERT INTO Users (UserID, FullName, Username, PasswordHash, IsActive, IsLocked, MustChangePassword, IsDeleted, FailedLoginAttempts, CreatedAt)
VALUES (11, N'Test 11', N'test11', N'hash', 1, 0, 0, 0, 0, GETUTCDATE());
SET IDENTITY_INSERT Users OFF;");
        }

        using (var context = CreateContext(_user))
        {
            var currentRank = new Rank { RankName = "Current", RankLevel = 1, BaseSalary = 1000m };
            var processedRank = new Rank { RankName = "Processed", RankLevel = 2, BaseSalary = 1200m };
            context.Ranks.AddRange(currentRank, processedRank);

            var batch = new SettlementsBatch
            {
                BatchNumber = $"B-{Guid.NewGuid():N}",
                ReceivedDate = DateTime.UtcNow,
                Status = "Draft",
                TotalCount = 0,
                TotalAmount = 0m,
                CreatedByUserID = 7
            };
            context.SettlementsBatches.Add(batch);
            context.SaveChanges();

            _currentRankId = currentRank.RankID;
            _processedRankId = processedRank.RankID;
            _batchId = batch.BatchID;
        }
    }

    private PensionDbContext CreateContext(ICurrentUserContext user) => new(_options, new AuditActorContext(user, new HttpContextAccessor()));

    private SettlementItem NewItem(string? notes = null) => new SettlementItem
    {
        BatchID = _batchId,
        CurrentRankID = _currentRankId,
        ProcessedRankID = _processedRankId,
        Amount = 100m,
        SerialNumber = 1,
        MilitaryNumber = "12345",
        Notes = notes
    };

    [Fact]
    public void AddedEntity_WithAuthenticatedUser_FillsCreatedAtAndCreatedByUserID()
    {
        using var context = CreateContext(_user);
        var item = NewItem("Item 1");
        context.SettlementItems.Add(item);
        context.SaveChanges();

        var stored = context.SettlementItems.AsNoTracking().Single(e => e.SettlementItemID == item.SettlementItemID);
        Assert.NotEqual(default(DateTime), stored.CreatedAt);
        Assert.Equal(7, stored.CreatedByUserID);
        Assert.Null(stored.UpdatedAt);
        Assert.Null(stored.UpdatedByUserID);
        Assert.False(stored.IsDeleted);
        Assert.Null(stored.DeletedAt);
        Assert.Null(stored.DeletedByUserID);
    }

    [Fact]
    public async Task AddedEntity_WithSaveChangesAsync_FillsAuditFields()
    {
        using var context = CreateContext(_user);
        var item = NewItem("Async item");
        context.SettlementItems.Add(item);
        await context.SaveChangesAsync();

        var stored = await context.SettlementItems.AsNoTracking().SingleAsync(e => e.SettlementItemID == item.SettlementItemID);
        Assert.Equal(7, stored.CreatedByUserID);
        Assert.NotEqual(default(DateTime), stored.CreatedAt);
    }

    [Fact]
    public void AddedEntity_WithoutAuthenticatedUser_ThrowsAndDoesNotSave()
    {
        using var context = CreateContext(new FakeUserContext(0));
        var item = NewItem("Item 2");
        context.SettlementItems.Add(item);

        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
        Assert.Empty(context.SettlementItems.AsNoTracking().Where(e => e.Notes == "Item 2"));
    }

    [Fact]
    public void AddedEntity_ServiceAuditValues_AreOverwrittenByInterceptor()
    {
        var explicitCreated = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        using var context = CreateContext(_user);
        var item = NewItem("Item 3");
        item.CreatedAt = explicitCreated;
        item.CreatedByUserID = 42;
        context.SettlementItems.Add(item);
        context.SaveChanges();

        var stored = context.SettlementItems.AsNoTracking().Single(e => e.SettlementItemID == item.SettlementItemID);
        Assert.NotEqual(explicitCreated, stored.CreatedAt);
        Assert.Equal(7, stored.CreatedByUserID);
    }

    [Fact]
    public void ModifiedEntity_FillsUpdatedAtAndUpdatedByUserID()
    {
        int id;
        using (var seed = CreateContext(_user))
        {
            var item = NewItem("Item 4");
            seed.SettlementItems.Add(item);
            seed.SaveChanges();
            id = item.SettlementItemID;
        }

        using var context = CreateContext(new FakeUserContext(9));
        var stored = context.SettlementItems.Single(e => e.SettlementItemID == id);
        stored.Notes = "Item 4 renamed";
        context.SaveChanges();

        using var verify = CreateContext(_user);
        var reloaded = verify.SettlementItems.AsNoTracking().Single(e => e.SettlementItemID == id);
        Assert.Equal(9, reloaded.UpdatedByUserID);
        Assert.NotNull(reloaded.UpdatedAt);
        Assert.Equal(7, reloaded.CreatedByUserID);
    }

    [Fact]
    public void ModifiedEntity_ServiceUpdatedValues_AreOverwrittenByInterceptor()
    {
        var explicitUpdated = new DateTime(2021, 2, 3, 0, 0, 0, DateTimeKind.Utc);

        int id;
        using (var seed = CreateContext(_user))
        {
            var item = NewItem("Item 5");
            seed.SettlementItems.Add(item);
            seed.SaveChanges();
            id = item.SettlementItemID;
        }

        using var context = CreateContext(new FakeUserContext(9));
        var stored = context.SettlementItems.Single(e => e.SettlementItemID == id);
        stored.Notes = "Item 5 renamed";
        stored.UpdatedAt = explicitUpdated;
        stored.UpdatedByUserID = 42;
        context.SaveChanges();

        using var verify = CreateContext(_user);
        var reloaded = verify.SettlementItems.AsNoTracking().Single(e => e.SettlementItemID == id);
        Assert.NotEqual(explicitUpdated, reloaded.UpdatedAt);
        Assert.Equal(9, reloaded.UpdatedByUserID);
    }

    [Fact]
    public void ModifiedEntity_ChangingCreatedAt_ThrowsAndDoesNotPersistChanges()
    {
        int id;
        using (var seed = CreateContext(_user))
        {
            var item = NewItem("Item 6");
            seed.SettlementItems.Add(item);
            seed.SaveChanges();
            id = item.SettlementItemID;
        }

        using var context = CreateContext(new FakeUserContext(9));
        var stored = context.SettlementItems.Single(e => e.SettlementItemID == id);
        stored.Notes = "Item 6 renamed";
        stored.CreatedAt = new DateTime(2022, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());

        using var verify = CreateContext(_user);
        var reloaded = verify.SettlementItems.AsNoTracking().Single(e => e.SettlementItemID == id);
        Assert.Equal("Item 6", reloaded.Notes);
    }

    [Fact]
    public void SoftDelete_FillsModificationAndDeletionFieldsWithSameActorAndTime()
    {
        int id;
        using (var seed = CreateContext(_user))
        {
            var item = NewItem("Item 7");
            seed.SettlementItems.Add(item);
            seed.SaveChanges();
            id = item.SettlementItemID;
        }

        using var context = CreateContext(new FakeUserContext(9));
        var stored = context.SettlementItems.Single(e => e.SettlementItemID == id);
        stored.IsDeleted = true;
        context.SaveChanges();

        using var verify = CreateContext(_user);
        var reloaded = verify.SettlementItems.IgnoreQueryFilters().AsNoTracking().Single(e => e.SettlementItemID == id);
        Assert.True(reloaded.IsDeleted);
        Assert.Equal(9, reloaded.UpdatedByUserID);
        Assert.Equal(9, reloaded.DeletedByUserID);
        Assert.NotNull(reloaded.UpdatedAt);
        Assert.NotNull(reloaded.DeletedAt);
        Assert.Equal(reloaded.UpdatedAt, reloaded.DeletedAt);
    }

    [Fact]
    public void SoftDeletedEntity_CannotBeEditedBeforeRestore()
    {
        int id;
        using (var deleteContext = CreateContext(_user))
        {
            var item = NewItem("Item 8");
            deleteContext.SettlementItems.Add(item);
            deleteContext.SaveChanges();
            id = item.SettlementItemID;

            var stored = deleteContext.SettlementItems.Single(e => e.SettlementItemID == id);
            stored.IsDeleted = true;
            deleteContext.SaveChanges();
        }

        using var context = CreateContext(new FakeUserContext(9));
        var deleted = context.SettlementItems.IgnoreQueryFilters().Single(e => e.SettlementItemID == id);
        deleted.Notes = "Should not be saved";

        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());

        using var verify = CreateContext(_user);
        var reloaded = verify.SettlementItems.IgnoreQueryFilters().AsNoTracking().Single(e => e.SettlementItemID == id);
        Assert.Equal("Item 8", reloaded.Notes);
    }

    [Fact]
    public void HardDelete_Throws()
    {
        int id;
        using (var seed = CreateContext(_user))
        {
            var item = NewItem("Item 9");
            seed.SettlementItems.Add(item);
            seed.SaveChanges();
            id = item.SettlementItemID;
        }

        using var context = CreateContext(new FakeUserContext(9));
        var stored = context.SettlementItems.Single(e => e.SettlementItemID == id);
        context.SettlementItems.Remove(stored);

        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
    }

    [Fact]
    public void Contract_AuditableEntity_And_SettlementItem()
    {
        Assert.True(typeof(ISoftDeletable).IsAssignableFrom(typeof(AuditableEntity)));
        Assert.True(typeof(ISoftDeletable).IsAssignableFrom(typeof(SettlementItem)));

        using var context = CreateContext(_user);
        Assert.DoesNotContain(
            context.Model.GetEntityTypes(),
            entityType => entityType.ClrType == typeof(AuditableEntity));

        var entityType = context.Model.FindEntityType(typeof(SettlementItem))!;
        Assert.Equal("SettlementItems", entityType.GetTableName());
        Assert.Null(entityType.BaseType);
        Assert.Null(entityType.FindProperty("Discriminator"));

        foreach (var columnName in new[]
        {
            "CreatedAt", "UpdatedAt", "CreatedByUserID", "UpdatedByUserID",
            "IsDeleted", "DeletedAt", "DeletedByUserID", "RowVersion"
        })
        {
            Assert.NotNull(entityType.FindProperty(columnName));
        }

        var queryFilter = entityType.GetQueryFilter();
        Assert.NotNull(queryFilter);
        Assert.Contains(nameof(ISoftDeletable.IsDeleted), queryFilter!.ToString());
    }

    public void Dispose()
    {
        using var context = CreateContext(new FakeUserContext(0));
        context.Database.EnsureDeleted();
    }

    private sealed class FakeUserContext(int userId) : ICurrentUserContext
    {
        public int GetCurrentUserId() => userId;
    }
}