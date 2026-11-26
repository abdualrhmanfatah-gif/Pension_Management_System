using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Inventory;
using PensionMS.Core.Interfaces;
using PensionMS.Infrastructure.Data;

namespace PensionMS.Tests;

public class InventoryItemAuditInheritanceTests : IDisposable
{
    private readonly PensionDbContext _dbContext;

    public InventoryItemAuditInheritanceTests()
    {
        var options = new DbContextOptionsBuilder<PensionDbContext>()
            .UseSqlServer("Server=(localdb)\\MSSQLLocalDB;Database=InventoryItemAuditInheritanceTests;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;

        _dbContext = new PensionDbContext(options);
    }

    [Fact]
    public void InventoryItem_IsStillMappedToInventoryItemsTableWithOriginalAuditColumns()
    {
        var entityType = _dbContext.Model.FindEntityType(typeof(InventoryItem));
        Assert.NotNull(entityType);
        Assert.Equal("InventoryItems", entityType!.GetTableName());

        foreach (var columnName in new[] { "CreatedAt", "UpdatedAt", "CreatedByUserID", "UpdatedByUserID" })
        {
            var property = entityType.FindProperty(columnName);
            Assert.NotNull(property);
            Assert.Equal(columnName, property!.GetColumnName());
        }
    }

    [Fact]
    public void AuditableEntity_IsNotAnEfEntityType_AndInventoryItemHasNoInheritanceMetadata()
    {
        Assert.DoesNotContain(
            _dbContext.Model.GetEntityTypes(),
            entityType => entityType.ClrType == typeof(AuditableEntity));

        var entityType = _dbContext.Model.FindEntityType(typeof(InventoryItem))!;
        Assert.Null(entityType.BaseType);
        Assert.Null(entityType.FindProperty("Discriminator"));
        Assert.DoesNotContain(
            entityType.GetProperties(),
            property => property.Name.Contains("Discriminator", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void InventoryItem_UserForeignKeysAndNavigations_AreUnchanged()
    {
        var entityType = _dbContext.Model.FindEntityType(typeof(InventoryItem))!;

        AssertUserRelationship(entityType, "CreatedByUserID", "CreatedByUser");
        AssertUserRelationship(entityType, "UpdatedByUserID", "UpdatedByUser");
    }

    [Fact]
    public void InventoryItem_RowVersionAndSoftDeleteMetadata_AreUnchanged()
    {
        var entityType = _dbContext.Model.FindEntityType(typeof(InventoryItem))!;

        var rowVersion = entityType.FindProperty(nameof(InventoryItem.RowVersion));
        Assert.NotNull(rowVersion);
        Assert.True(rowVersion!.IsConcurrencyToken);
        Assert.Equal(ValueGenerated.OnAddOrUpdate, rowVersion.ValueGenerated);

        Assert.NotNull(entityType.FindProperty(nameof(InventoryItem.IsDeleted)));
        Assert.NotNull(entityType.FindProperty(nameof(InventoryItem.DeletedAt)));
        Assert.NotNull(entityType.FindProperty(nameof(InventoryItem.DeletedByUserID)));

        var queryFilter = entityType.GetQueryFilter();
        Assert.NotNull(queryFilter);
        Assert.Contains(nameof(ISoftDeletable.IsDeleted), queryFilter!.ToString());

        var deletedByFk = Assert.Single(entityType.GetForeignKeys()
            .Where(foreignKey => foreignKey.Properties.Any(property => property.Name == nameof(ISoftDeletable.DeletedByUserID))));
        Assert.Equal(typeof(User), deletedByFk.PrincipalEntityType.ClrType);
        Assert.Equal(DeleteBehavior.SetNull, deletedByFk.DeleteBehavior);
    }

    private static void AssertUserRelationship(IEntityType entityType, string foreignKeyName, string navigationName)
    {
        var navigation = entityType.FindNavigation(navigationName);
        Assert.NotNull(navigation);
        Assert.Equal(typeof(User), navigation!.TargetEntityType.ClrType);

        var foreignKey = Assert.Single(entityType.GetForeignKeys()
            .Where(candidate => candidate.Properties.Any(property => property.Name == foreignKeyName)));
        Assert.Equal(foreignKeyName, Assert.Single(foreignKey.Properties).Name);
        Assert.Equal("UserID", Assert.Single(foreignKey.PrincipalKey.Properties).Name);
        Assert.Equal(typeof(User), foreignKey.PrincipalEntityType.ClrType);
        Assert.Equal(DeleteBehavior.Restrict, foreignKey.DeleteBehavior);
        Assert.Equal(foreignKeyName, Assert.Single(navigation.ForeignKey.Properties).Name);
    }

    public void Dispose()
    {
        _dbContext.Dispose();
    }
}
