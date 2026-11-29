using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Inventory;
using PensionMS.Core.Interfaces;
using PensionMS.Infrastructure.Data;
using PensionMS.Infrastructure.Services.Security;
using Xunit;

namespace PensionMS.Tests;

/// <summary>
/// Contract of audit-field population after the central interceptor became
/// the sole owner of these fields.
/// </summary>
public class AuditFieldPopulationTests : IDisposable
{
    private readonly string _databaseName = $"PensionMS_AuditFields_{Guid.NewGuid():N}";
    private readonly DbContextOptions<PensionDbContext> _options;
    private readonly FakeUserContext _user = new(7);

    public AuditFieldPopulationTests()
    {
        _options = new DbContextOptionsBuilder<PensionDbContext>()
            .UseSqlServer($"Server=(localdb)\\MSSQLLocalDB;Database={_databaseName};Trusted_Connection=True;TrustServerCertificate=True")
            .Options;

        using var context = CreateContext(new FakeUserContext(0));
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

    [Fact]
    public void AddedEntity_WithAuthenticatedUser_FillsCreatedAtAndCreatedByUserID()
    {
        using var context = CreateContext(_user);
        var item = NewItem("Item 1");
        context.InventoryItems.Add(item);
        context.SaveChanges();

        var stored = context.InventoryItems.AsNoTracking().Single(e => e.InventoryItemID == item.InventoryItemID);
        Assert.NotEqual(default(DateTime), stored.CreatedAt);
        Assert.Equal(7, stored.CreatedByUserID);
        Assert.Null(stored.UpdatedAt);
        Assert.Null(stored.UpdatedByUserID);
        Assert.False(stored.IsDeleted);
        Assert.Null(stored.DeletedAt);
        Assert.Null(stored.DeletedByUserID);
    }

    [Fact]
    public void AddedEntity_WithoutAuthenticatedUser_ThrowsAndDoesNotSave()
    {
        using var context = CreateContext(new FakeUserContext(0));
        var item = NewItem("Item 2");
        context.InventoryItems.Add(item);

        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
        Assert.Empty(context.InventoryItems.AsNoTracking().Where(e => e.ItemName == "Item 2"));
    }

    [Fact]
    public void AddedEntity_ServiceAuditValues_AreOverwrittenByInterceptor()
    {
        var explicitCreated = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        using var context = CreateContext(_user);
        var item = NewItem("Item 3");
        item.CreatedAt = explicitCreated;
        item.CreatedByUserID = 42;
        context.InventoryItems.Add(item);
        context.SaveChanges();

        var stored = context.InventoryItems.AsNoTracking().Single(e => e.InventoryItemID == item.InventoryItemID);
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
            seed.InventoryItems.Add(item);
            seed.SaveChanges();
            id = item.InventoryItemID;
        }

        using var context = CreateContext(new FakeUserContext(9));
        var stored = context.InventoryItems.Single(e => e.InventoryItemID == id);
        stored.ItemName = "Item 4 renamed";
        context.SaveChanges();

        using var verify = CreateContext(_user);
        var reloaded = verify.InventoryItems.AsNoTracking().Single(e => e.InventoryItemID == id);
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
            seed.InventoryItems.Add(item);
            seed.SaveChanges();
            id = item.InventoryItemID;
        }

        using var context = CreateContext(new FakeUserContext(9));
        var stored = context.InventoryItems.Single(e => e.InventoryItemID == id);
        stored.ItemName = "Item 5 renamed";
        stored.UpdatedAt = explicitUpdated;
        stored.UpdatedByUserID = 42;
        context.SaveChanges();

        using var verify = CreateContext(_user);
        var reloaded = verify.InventoryItems.AsNoTracking().Single(e => e.InventoryItemID == id);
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
            seed.InventoryItems.Add(item);
            seed.SaveChanges();
            id = item.InventoryItemID;
        }

        using var context = CreateContext(new FakeUserContext(9));
        var stored = context.InventoryItems.Single(e => e.InventoryItemID == id);
        stored.ItemName = "Item 6 renamed";
        stored.CreatedAt = new DateTime(2022, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());

        using var verify = CreateContext(_user);
        var reloaded = verify.InventoryItems.AsNoTracking().Single(e => e.InventoryItemID == id);
        Assert.Equal("Item 6", reloaded.ItemName);
    }

    [Fact]
    public void ModifiedEntity_ChangingCreatedByUserID_ThrowsAndDoesNotPersistChanges()
    {
        int id;
        using (var seed = CreateContext(_user))
        {
            var item = NewItem("Item 7");
            seed.InventoryItems.Add(item);
            seed.SaveChanges();
            id = item.InventoryItemID;
        }

        using var context = CreateContext(new FakeUserContext(9));
        var stored = context.InventoryItems.Single(e => e.InventoryItemID == id);
        stored.ItemName = "Item 7 renamed";
        stored.CreatedByUserID = 999;

        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());

        using var verify = CreateContext(_user);
        var reloaded = verify.InventoryItems.AsNoTracking().Single(e => e.InventoryItemID == id);
        Assert.Equal("Item 7", reloaded.ItemName);
        Assert.Equal(7, reloaded.CreatedByUserID);
    }

    [Fact]
    public void SoftDelete_FillsModificationAndDeletionFieldsWithSameActorAndTime()
    {
        int id;
        using (var seed = CreateContext(_user))
        {
            var item = NewItem("Item 8");
            seed.InventoryItems.Add(item);
            seed.SaveChanges();
            id = item.InventoryItemID;
        }

        using var context = CreateContext(new FakeUserContext(9));
        var stored = context.InventoryItems.Single(e => e.InventoryItemID == id);
        stored.IsDeleted = true;
        context.SaveChanges();

        using var verify = CreateContext(_user);
        var reloaded = verify.InventoryItems.IgnoreQueryFilters().AsNoTracking().Single(e => e.InventoryItemID == id);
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
        using (var seed = CreateContext(_user))
        {
            var item = NewItem("Item 9");
            seed.InventoryItems.Add(item);
            seed.SaveChanges();
            id = item.InventoryItemID;
        }

        using (var deleteContext = CreateContext(new FakeUserContext(9)))
        {
            var item = deleteContext.InventoryItems.Single(e => e.InventoryItemID == id);
            item.IsDeleted = true;
            deleteContext.SaveChanges();
        }

        using var context = CreateContext(new FakeUserContext(9));
        var deleted = context.InventoryItems.IgnoreQueryFilters().Single(e => e.InventoryItemID == id);
        deleted.ItemName = "Should not be saved";

        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());

        using var verify = CreateContext(_user);
        var reloaded = verify.InventoryItems.IgnoreQueryFilters().AsNoTracking().Single(e => e.InventoryItemID == id);
        Assert.Equal("Item 9", reloaded.ItemName);
    }

    [Fact]
    public void Restore_ClearsDeletionFieldsAndUpdatesModificationFields()
    {
        int id;
        using (var seed = CreateContext(_user))
        {
            var item = NewItem("Item 10");
            seed.InventoryItems.Add(item);
            seed.SaveChanges();
            id = item.InventoryItemID;
        }

        using (var deleteContext = CreateContext(new FakeUserContext(9)))
        {
            var item = deleteContext.InventoryItems.Single(e => e.InventoryItemID == id);
            item.IsDeleted = true;
            deleteContext.SaveChanges();
        }

        using var context = CreateContext(new FakeUserContext(11));
        var deleted = context.InventoryItems.IgnoreQueryFilters().Single(e => e.InventoryItemID == id);
        deleted.IsDeleted = false;
        context.SaveChanges();

        using var verify = CreateContext(_user);
        var reloaded = verify.InventoryItems.IgnoreQueryFilters().AsNoTracking().Single(e => e.InventoryItemID == id);
        Assert.False(reloaded.IsDeleted);
        Assert.Null(reloaded.DeletedAt);
        Assert.Null(reloaded.DeletedByUserID);
        Assert.Equal(11, reloaded.UpdatedByUserID);
        Assert.NotNull(reloaded.UpdatedAt);
        Assert.Equal(7, reloaded.CreatedByUserID);
    }

    [Fact]
    public void HardDelete_Throws()
    {
        int id;
        using (var seed = CreateContext(_user))
        {
            var item = NewItem("Item 11");
            seed.InventoryItems.Add(item);
            seed.SaveChanges();
            id = item.InventoryItemID;
        }

        using var context = CreateContext(new FakeUserContext(9));
        var stored = context.InventoryItems.Single(e => e.InventoryItemID == id);
        context.InventoryItems.Remove(stored);

        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
    }

    [Fact]
    public async Task AsyncSaveChanges_PopulatesFields()
    {
        using var context = CreateContext(_user);
        var item = NewItem("Item 12");
        context.InventoryItems.Add(item);
        await context.SaveChangesAsync();

        var stored = await context.InventoryItems.AsNoTracking().SingleAsync(e => e.InventoryItemID == item.InventoryItemID);
        Assert.Equal(7, stored.CreatedByUserID);
        Assert.NotEqual(default(DateTime), stored.CreatedAt);
    }

    [Fact]
    public void Contract_AuditableEntity_IsSoftDeletable_And_NotAnEfEntityType()
    {
        Assert.True(typeof(ISoftDeletable).IsAssignableFrom(typeof(AuditableEntity)));
        Assert.True(typeof(ISoftDeletable).IsAssignableFrom(typeof(InventoryItem)));

        using var context = CreateContext(_user);
        Assert.DoesNotContain(
            context.Model.GetEntityTypes(),
            entityType => entityType.ClrType == typeof(AuditableEntity));

        var entityType = context.Model.FindEntityType(typeof(InventoryItem))!;
        Assert.Equal("InventoryItems", entityType.GetTableName());
        Assert.Null(entityType.BaseType);
        Assert.Null(entityType.FindProperty("Discriminator"));

        foreach (var columnName in new[]
        {
            "CreatedAt", "UpdatedAt", "CreatedByUserID", "UpdatedByUserID",
            "IsDeleted", "DeletedAt", "DeletedByUserID"
        })
        {
            Assert.NotNull(entityType.FindProperty(columnName));
        }

        var queryFilter = entityType.GetQueryFilter();
        Assert.NotNull(queryFilter);
        Assert.Contains(nameof(ISoftDeletable.IsDeleted), queryFilter!.ToString());
    }

    private PensionDbContext CreateContext(ICurrentUserContext? userContext) =>
        new(_options, userContext is null ? null : new AuditActorContext(userContext, new HttpContextAccessor()));

    private static InventoryItem NewItem(string name) => new()
    {
        ItemName = name,
        ItemCode = $"CODE-{name.GetHashCode():X}",
        Unit = "قطعة"
    };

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
