using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using PensionMS.Core.Entities;
using PensionMS.Infrastructure.Data;
using PensionMS.Infrastructure.Repositories;

namespace PensionMS.IntegrationTests;

public class FinancialEntitlementSchemaSqlTests(FinancialEntitlementSchemaDatabases schemas)
    : IClassFixture<FinancialEntitlementSchemaDatabases>
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EfAndRollout_EnforceTheSameTrustedConstraints_AndDoNotRepairHistory(bool ddl)
    {
        await using var db = schemas.Open(ddl);
        var metadata = db.GetService<IDesignTimeModel>().Model;
        var effect = metadata.FindEntityType(typeof(FinancialEntitlement))!;
        Assert.True(effect.FindProperty(nameof(FinancialEntitlement.RankID))!.IsNullable);
        var source = metadata.FindEntityType(typeof(SettlementItem))!;
        Assert.True(source.FindProperty(nameof(SettlementItem.FinancialEntitlementID))!.IsNullable);
        var reference = Assert.Single(source.GetForeignKeys().Where(f => f.PrincipalEntityType.ClrType == typeof(FinancialEntitlement)));
        Assert.Equal(new[] { "FinancialEntitlementID", "RetireeID" }, reference.Properties.Select(p => p.Name));
        Assert.Equal(DeleteBehavior.Restrict, reference.DeleteBehavior);
        var trusted = await db.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS [Value] FROM sys.foreign_keys WHERE name IN (
            'FK_FinancialEntitlements_Ranks_RankID',
            'FK_SettlementItems_FinancialEntitlements_FinancialEntitlementID_RetireeID')
            AND is_disabled=0 AND is_not_trusted=0 AND delete_referential_action=0
            """).SingleAsync();
        Assert.Equal(2, trusted);
        var indexes = await db.Database.SqlQueryRaw<string>("""
            SELECT name AS [Value] FROM sys.indexes WHERE is_unique=1 AND has_filter=1
            AND name IN ('IX_FinancialEntitlements_RetireeID_EffectiveDate_RankID_Amount',
                'IX_SettlementItems_FinancialEntitlementID')
            AND filter_definition NOT LIKE '%IsDeleted%'
            """).ToListAsync();
        Assert.Equal(2, indexes.Count);
        if (ddl)
        {
            var old = schemas.Legacy!;
            var row = await db.FinancialEntitlements.SingleAsync(e => e.EntitlementID == old.EntitlementId);
            Assert.Null(row.RankID);
            Assert.Equal(old.Amount, row.Amount);
            Assert.Equal(old.EffectiveDate, row.EffectiveDate);
            Assert.Equal(old.RowVersion, row.RowVersion);
            var item = await db.SettlementItems.FindAsync(old.ItemId);
            Assert.Null(item!.FinancialEntitlementID);
            Assert.Equal(old.ItemVersion, item.RowVersion);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task DuplicateKnownKey_IsRejected_IncludingSoftDeletedRows(bool ddl, bool deleted)
    {
        await using var db = schemas.Open(ddl);
        var seed = await ProofSeed.CreateAsync(db, false);
        var first = new FinancialEntitlement { RetireeID = seed.RetireeId, RankID = seed.RankId,
            Amount = 100, EffectiveDate = seed.Day, IsDeleted = deleted };
        db.Add(first);
        await db.SaveChangesAsync();
        db.Add(new FinancialEntitlement { RetireeID = seed.RetireeId, RankID = seed.RankId, Amount = 100, EffectiveDate = seed.Day });
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(2601, Assert.IsType<Microsoft.Data.SqlClient.SqlException>(error.InnerException).Number);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Links_RequireSameRetiree_AndCannotBeSharedByAnotherItem(bool ddl)
    {
        await using var db = schemas.Open(ddl);
        var seed = await ProofSeed.CreateAsync(db, false);
        var row = new FinancialEntitlement { RetireeID = seed.RetireeId, RankID = seed.RankId,
            Amount = 100, EffectiveDate = seed.Day };
        db.Add(row);
        await db.SaveChangesAsync();
        var item = await db.SettlementItems.FindAsync(seed.ItemId);
        item!.FinancialEntitlementID = row.EntitlementID;
        item.ExecutedAt = seed.ExecutedAt;
        item.ExecutedByUserID = seed.ActorId;
        await db.SaveChangesAsync();
        item.IsDeleted = true;
        await db.SaveChangesAsync();
        var second = new SettlementItem { BatchID = seed.BatchId, CurrentRankID = seed.RankId, ProcessedRankID = seed.RankId,
            RetireeID = seed.OtherRetireeId, FinancialEntitlementID = row.EntitlementID, ExecutedAt = seed.ExecutedAt,
            ExecutedByUserID = seed.ActorId };
        db.Add(second);
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.Entry(second).State = EntityState.Detached;
        second.RetireeID = seed.RetireeId;
        db.Add(second);
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(2601, Assert.IsType<Microsoft.Data.SqlClient.SqlException>(error.InnerException).Number);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProductionWriter_WorksOnBothSchemas_WithoutAFile(bool ddl)
    {
        await using var db = schemas.Open(ddl);
        var seed = await ProofSeed.CreateAsync(db, false);
        var retiree = await db.Retirees.Include(r => r.ApprovalItem).SingleAsync(r => r.RetireeID == seed.RetireeId);
        retiree.ApprovalItem.RankID = seed.RankId;
        retiree.ApprovalItem.RetirementDate = new DateOnly(2020, 1, 1);
        await db.SaveChangesAsync();
        using var unit = new UnitOfWork(db);
        var access = PensionMS.Testing.TestPensionAccess.All(unit);
        var financial = new PensionMS.Infrastructure.Services.Pension.Entitlements.FinancialEntitlementService(unit,
            Moq.Mock.Of<PensionMS.Core.Interfaces.INotificationService>(), Moq.Mock.Of<PensionMS.Core.Interfaces.IImmutableAuditService>(), access);
        await unit.BeginTransactionAsync();
        var applied = await financial.ApplySettlementAsync(seed.ItemId, seed.RetireeId, seed.ActorId, seed.ExecutedAt);
        Assert.True(applied.IsSuccess, applied.Message);
        var item = await db.SettlementItems.FindAsync(seed.ItemId);
        item!.RetireeID = seed.RetireeId;
        item.ExecutedAt = seed.ExecutedAt;
        item.ExecutedByUserID = seed.ActorId;
        item.FinancialEntitlementID = applied.Data!.Entitlement.EntitlementID;
        await unit.SaveChangesAsync();
        await unit.CommitAsync();
        db.ChangeTracker.Clear();
        Assert.Equal(2, await db.FinancialEntitlements.CountAsync(e => e.RetireeID == seed.RetireeId));
        Assert.False(await db.RetirementFiles.AnyAsync(f => f.RetireeID == seed.RetireeId));
        Assert.Equal(100m, (await db.FinancialEntitlements.FindAsync(item.FinancialEntitlementID))!.Amount);
    }
}

public sealed class FinancialEntitlementSchemaDatabases : IAsyncLifetime
{
    private readonly SqlTestDatabase _ef = new();
    private readonly SqlTestDatabase _ddl = new();
    public ProofLegacy? Legacy { get; private set; }
    public PensionDbContext Open(bool ddl) => (ddl ? _ddl : _ef).OpenContext();
    public async Task InitializeAsync()
    {
        try
        {
            await _ef.InitializeAsync();
            await _ddl.InitializeAsync(options => new LegacyEntitlementContext(options));
            await using (var old = _ddl.OpenContext(options => new LegacyEntitlementContext(options)))
            {
                var seed = await ProofSeed.CreateAsync(old, false);
                var row = new FinancialEntitlement { RetireeID = seed.RetireeId, Amount = 4321.25m,
                    EffectiveDate = seed.Day.AddHours(13), Notes = "تاريخ بلا رتبة" };
                old.Add(row);
                var item = await old.SettlementItems.FindAsync(seed.ItemId);
                item!.ExecutedAt = seed.ExecutedAt;
                item.ExecutedByUserID = seed.ActorId;
                await old.SaveChangesAsync();
                Legacy = new(seed, row.EntitlementID, row.EffectiveDate, row.Amount, row.RowVersion!,
                    item.SettlementItemID, item.ExecutedAt.Value, item.RowVersion!);
            }
            var script = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "scripts", "financial-entitlements.sql"));
            await using var db = _ddl.OpenContext();
            await db.Database.ExecuteSqlRawAsync(script);
            await db.Database.ExecuteSqlRawAsync(script);
        }
        catch { await DisposeAsync(); throw; }
    }
    public async Task DisposeAsync()
    {
        try { await _ef.DisposeAsync(); }
        finally { await _ddl.DisposeAsync(); }
    }
}
