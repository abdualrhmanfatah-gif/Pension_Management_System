using Microsoft.EntityFrameworkCore;
using PensionMS.Core.Entities;
using PensionMS.Infrastructure.Data;

namespace PensionMS.IntegrationTests;

// Models the schema before S1, solely to prove a rollout against populated legacy rows.
public class LegacyEntitlementContext(DbContextOptions<PensionDbContext> options) : PensionDbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        var item = modelBuilder.Entity<SettlementItem>();
        foreach (var fk in item.Metadata.GetForeignKeys()
            .Where(f => f.Properties.Any(p => p.Name == nameof(SettlementItem.FinancialEntitlementID))).ToList())
            item.Metadata.RemoveForeignKey(fk);
        item.Metadata.RemoveCheckConstraint("CK_SettlementItems_FinancialLink");
        item.Ignore(e => e.FinancialEntitlementID);
        var entitlement = modelBuilder.Entity<FinancialEntitlement>();
        entitlement.Ignore(e => e.Rank);
        entitlement.Ignore(e => e.RankID);
        foreach (var key in entitlement.Metadata.GetKeys().Where(k => !k.IsPrimaryKey()).ToList())
            entitlement.Metadata.RemoveKey(key);
        entitlement.Metadata.RemoveCheckConstraint("CK_FinancialEntitlements_KnownRank");
    }
}
