using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Moq;
using PensionMS.API.Interceptors;
using PensionMS.Core.Constants;
using PensionMS.Core.DTOs.Notifications;
using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Pension.Entitlements;
using PensionMS.Core.Entities.Settlements;
using PensionMS.Core.Interfaces;
using PensionMS.Core.Interfaces.Notifications;
using PensionMS.Infrastructure.Data;
using PensionMS.Infrastructure.Repositories;
using PensionMS.Infrastructure.Services.Audit;
using PensionMS.Infrastructure.Services.Notifications;
using PensionMS.Infrastructure.Services.Security;

namespace PensionMS.IntegrationTests;

// S0 experiments, not a production writer or rollout script. Both schema paths must
// prove the same guarantees and expose the same gaps before S1 can consume them.
public class FinancialEntitlementIntegritySqlTests(FinancialEntitlementProofDatabases databases)
    : IClassFixture<FinancialEntitlementProofDatabases>
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CandidateSchema_HasTrustedCompositeReferenceAndUnfilteredOwnership(bool ddl)
    {
        await using var db = databases.OpenContext(ddl);
        var entitlement = db.Model.FindEntityType(typeof(FinancialEntitlement))!;
        Assert.True(entitlement.FindProperty(EntitlementProofContext.RankProperty)!.IsNullable);
        Assert.Equal(18, entitlement.FindProperty(nameof(FinancialEntitlement.Amount))!.GetPrecision());
        Assert.Equal(2, entitlement.FindProperty(nameof(FinancialEntitlement.Amount))!.GetScale());
        var item = db.Model.FindEntityType(typeof(SettlementItem))!;
        var reference = Assert.Single(item.GetForeignKeys(), fk => fk.PrincipalEntityType == entitlement);
        Assert.Equal(new[] { EntitlementProofContext.LinkProperty, nameof(SettlementItem.RetireeID) },
            reference.Properties.Select(p => p.Name));
        Assert.Equal(new[] { nameof(FinancialEntitlement.EntitlementID), nameof(FinancialEntitlement.RetireeID) },
            reference.PrincipalKey.Properties.Select(p => p.Name));
        Assert.Equal(DeleteBehavior.Restrict, reference.DeleteBehavior);
        var catalog = await db.Database.SqlQueryRaw<string>("""
            SELECT name AS [Value] FROM sys.foreign_keys
            WHERE name IN ('FK_Proof_Entitlement_Rank', 'FK_Proof_Settlement_Entitlement')
              AND is_disabled = 0 AND is_not_trusted = 0 AND delete_referential_action = 0
            """).ToListAsync();
        Assert.Equal(2, catalog.Count);
        var filter = await db.Database.SqlQueryRaw<string>("""
            SELECT filter_definition AS [Value] FROM sys.indexes
            WHERE object_id = OBJECT_ID('dbo.SettlementItems')
              AND name = 'UX_Proof_Settlement_Entitlement' AND is_unique = 1
            """).SingleAsync();
        Assert.Contains("FinancialEntitlementID", filter);
        Assert.DoesNotContain("IsDeleted", filter);
        // Read the actual FK column pairs, not just an identically named constraint.
        var pairs = await db.Database.SqlQueryRaw<string>("""
            SELECT pc.name + ':' + rc.name AS [Value]
            FROM sys.foreign_key_columns fkc
            JOIN sys.foreign_keys fk ON fk.object_id = fkc.constraint_object_id
            JOIN sys.columns pc ON pc.object_id = fkc.parent_object_id AND pc.column_id = fkc.parent_column_id
            JOIN sys.columns rc ON rc.object_id = fkc.referenced_object_id AND rc.column_id = fkc.referenced_column_id
            WHERE fk.name = 'FK_Proof_Settlement_Entitlement'
            """).ToListAsync();
        Assert.Contains("FinancialEntitlementID:EntitlementID", pairs);
        Assert.Contains("RetireeID:RetireeID", pairs);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SameRetireeReference_RoundTripsGeneratedKeyAndStoredAmount(bool ddl)
    {
        var seed = await SeedAsync(ddl);
        int id;
        await using (var db = databases.OpenContext(ddl))
        using (var unit = new UnitOfWork(db))
        {
            await unit.BeginTransactionAsync();
            await unit.LockRetireeEntitlementsAsync(seed.RetireeId);
            var row = AddEntitlement(db, seed, 123456.78m);
            await unit.SaveChangesAsync();
            id = row.EntitlementID;
            Assert.True(id > 0);
            var item = await db.SettlementItems.FindAsync(seed.ItemId);
            Link(db, item!, seed, id);
            await unit.SaveChangesAsync();
            await unit.CommitAsync();
        }
        // A later rank price must not alter the persisted result reached by identity.
        await using (var db = databases.OpenContext(ddl))
            await db.Ranks.Where(r => r.RankID == seed.RankId).ExecuteUpdateAsync(s => s.SetProperty(r => r.BaseSalary, 999999m));
        await using var verify = databases.OpenContext(ddl);
        var saved = await verify.SettlementItems.Where(i => i.SettlementItemID == seed.ItemId)
            .Select(i => EF.Property<int?>(i, EntitlementProofContext.LinkProperty)).SingleAsync();
        Assert.Equal(id, saved);
        var effect = await verify.FinancialEntitlements.SingleAsync(e => e.EntitlementID == saved);
        Assert.Equal(seed.RetireeId, effect.RetireeID);
        Assert.Equal(123456.78m, effect.Amount);
        Assert.Equal(seed.Day, effect.EffectiveDate);
        Assert.Equal(seed.RankId, verify.Entry(effect).Property<int?>(EntitlementProofContext.RankProperty).CurrentValue);
        var deletion = await Assert.ThrowsAsync<SqlException>(() => verify.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM dbo.FinancialEntitlements WHERE EntitlementID = {id}"));
        Assert.Equal(547, deletion.Number);
    }

    [Theory]
    [InlineData(false, "missing", 547)]
    [InlineData(true, "missing", 547)]
    [InlineData(false, "foreign", 547)]
    [InlineData(true, "foreign", 547)]
    [InlineData(false, "null-retiree", 547)]
    [InlineData(true, "null-retiree", 547)]
    public async Task InvalidReference_IsRejectedBySql(bool ddl, string reason, int error)
    {
        var seed = await SeedAsync(ddl);
        await using var db = databases.OpenContext(ddl);
        var row = AddEntitlement(db, seed, 100);
        if (reason == "foreign") row.RetireeID = seed.OtherRetireeId;
        await db.SaveChangesAsync();
        int? retireeId = reason == "null-retiree" ? null : seed.RetireeId;
        var effectId = reason == "missing" ? int.MaxValue : row.EntitlementID;
        var exception = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.SettlementItems SET FinancialEntitlementID = {effectId}, RetireeID = {retireeId},
                ExecutedAt = {seed.ExecutedAt}, ExecutedByUserID = {seed.ActorId}
            WHERE SettlementItemID = {seed.ItemId}
            """));
        Assert.Equal(error, exception.Number);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReferenceCannotBeReused_EvenAfterSoftDeletion_OrInOneStatement(bool ddl)
    {
        var seed = await SeedAsync(ddl);
        await using var db = databases.OpenContext(ddl);
        var effect = AddEntitlement(db, seed, 100);
        var second = AddItem(db, seed);
        await db.SaveChangesAsync();
        var multi = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.SettlementItems SET FinancialEntitlementID = {effect.EntitlementID},
                ExecutedAt = {seed.ExecutedAt}, ExecutedByUserID = {seed.ActorId}
            WHERE SettlementItemID IN ({seed.ItemId}, {second.SettlementItemID})
            """));
        Assert.Equal(2601, multi.Number);
        Assert.Equal(0, await db.SettlementItems.Where(i => i.RetireeID == seed.RetireeId)
            .CountAsync(i => EF.Property<int?>(i, EntitlementProofContext.LinkProperty) != null));
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.SettlementItems SET FinancialEntitlementID = {effect.EntitlementID},
                ExecutedAt = {seed.ExecutedAt}, ExecutedByUserID = {seed.ActorId}, IsDeleted = 1
            WHERE SettlementItemID = {seed.ItemId}
            """);
        var reused = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.SettlementItems SET FinancialEntitlementID = {effect.EntitlementID},
                ExecutedAt = {seed.ExecutedAt}, ExecutedByUserID = {seed.ActorId}
            WHERE SettlementItemID = {second.SettlementItemID}
            """));
        Assert.Equal(2601, reused.Number);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DuplicateFinancialKey_IsRejectedAcrossSourcesAndSoftDeletion(bool ddl)
    {
        var seed = await SeedAsync(ddl);
        await using var db = databases.OpenContext(ddl);
        var row = AddEntitlement(db, seed, 100);
        row.IsDeleted = true;
        await db.SaveChangesAsync();
        var duplicate = AddEntitlement(db, seed, 100);
        duplicate.BatchID = seed.BatchId;
        duplicate.EndDate = seed.Day.AddDays(2);
        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(2601, Assert.IsType<SqlException>(exception.InnerException).Number);
    }

    [Theory]
    [InlineData(false, "rank")]
    [InlineData(true, "rank")]
    [InlineData(false, "time")]
    [InlineData(true, "time")]
    [InlineData(false, "amount")]
    [InlineData(true, "amount")]
    public async Task CompleteRows_RejectInvalidRankDayOrAmount(bool ddl, string reason)
    {
        var seed = await SeedAsync(ddl);
        await using var db = databases.OpenContext(ddl);
        var row = AddEntitlement(db, seed, reason == "amount" ? 0 : 100);
        if (reason == "rank") db.Entry(row).Property<int?>(EntitlementProofContext.RankProperty).CurrentValue = int.MaxValue;
        if (reason == "time") row.EffectiveDate = seed.Day.AddHours(1);
        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(547, Assert.IsType<SqlException>(exception.InnerException).Number);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreexistingLegacyRows_RemainUnchanged_AndDoNotBlockIndependentWrites(bool ddl)
    {
        var legacy = databases.Legacy(ddl);
        await using var db = databases.OpenContext(ddl);
        var row = await db.FinancialEntitlements.SingleAsync(e => e.EntitlementID == legacy.EntitlementId);
        Assert.Null(db.Entry(row).Property<int?>(EntitlementProofContext.RankProperty).CurrentValue);
        Assert.Equal(legacy.EffectiveDate, row.EffectiveDate);
        Assert.Equal(legacy.Amount, row.Amount);
        Assert.Equal(legacy.RowVersion, row.RowVersion);
        var item = await db.SettlementItems.SingleAsync(i => i.SettlementItemID == legacy.ItemId);
        Assert.Null(db.Entry(item).Property<int?>(EntitlementProofContext.LinkProperty).CurrentValue);
        Assert.Equal(legacy.Execution, item.ExecutedAt);
        Assert.Equal(legacy.ItemVersion, item.RowVersion);
        var independent = AddEntitlement(db, legacy.Seed, legacy.Amount + 1);
        independent.EffectiveDate = legacy.EffectiveDate.Date.AddDays(1);
        await db.SaveChangesAsync();
        Assert.True(independent.EntitlementID > 0);
        await db.Entry(row).ReloadAsync();
        Assert.Equal(legacy.RowVersion, row.RowVersion);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FilteredIndex_AdmitsUnknownLegacyRankCollision_ThisDoesNotProveGlobalUniqueness(bool ddl)
    {
        var legacy = databases.Legacy(ddl);
        await using var db = databases.OpenContext(ddl);
        var candidate = AddEntitlement(db, legacy.Seed, legacy.Amount);
        candidate.EffectiveDate = legacy.EffectiveDate.Date;
        await db.SaveChangesAsync();
        var ambiguous = await db.FinancialEntitlements.IgnoreQueryFilters()
            .Where(e => e.RetireeID == legacy.Seed.RetireeId && e.EffectiveDate.Date == legacy.EffectiveDate.Date && e.Amount == legacy.Amount)
            .Select(e => EF.Property<int?>(e, EntitlementProofContext.RankProperty)).ToListAsync();
        Assert.Contains(null, ambiguous);
        Assert.Contains(legacy.Seed.RankId, ambiguous);
        // Acceptance of this SQL write is a counterexample to the proposed guarantee.
        // S1/S2 must not treat a successful filtered-index insert as proof of REQ-07.
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StatelessConstraints_AdmitNewIncompleteRowsAndReferenceChanges_D04RemainsOpen(bool ddl)
    {
        var seed = await SeedAsync(ddl);
        await using var db = databases.OpenContext(ddl);
        var first = AddEntitlement(db, seed, 100);
        var second = AddEntitlement(db, seed, 200);
        var incomplete = new FinancialEntitlement { RetireeID = seed.RetireeId, Amount = 300, EffectiveDate = seed.Day };
        db.Add(incomplete);
        await db.SaveChangesAsync();
        // A new execution with no link is indistinguishable from legacy in a row CHECK.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.SettlementItems SET ExecutedAt = {seed.ExecutedAt}, ExecutedByUserID = {seed.ActorId}
            WHERE SettlementItemID = {seed.ItemId}
            """);
        foreach (int? id in new int?[] { first.EntitlementID, second.EntitlementID, null })
        {
            Assert.Equal(1, await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE dbo.SettlementItems SET FinancialEntitlementID = {id}
                WHERE SettlementItemID = {seed.ItemId}
                """));
        }
        Assert.Null(await db.SettlementItems.Where(i => i.SettlementItemID == seed.ItemId)
            .Select(i => EF.Property<int?>(i, EntitlementProofContext.LinkProperty)).SingleAsync());
        Assert.Null(db.Entry(incomplete).Property<int?>(EntitlementProofContext.RankProperty).CurrentValue);
        var another = AddItem(db, seed);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.SettlementItems SET FinancialEntitlementID = CASE
                WHEN SettlementItemID = {seed.ItemId} THEN {first.EntitlementID} ELSE {second.EntitlementID} END,
                ExecutedAt = {seed.ExecutedAt}, ExecutedByUserID = {seed.ActorId}
            WHERE SettlementItemID IN ({seed.ItemId}, {another.SettlementItemID})
            """);
        Assert.Equal(2, await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.SettlementItems SET FinancialEntitlementID = NULL
            WHERE SettlementItemID IN ({seed.ItemId}, {another.SettlementItemID})
            """));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConcurrentWriters_SerializeOnExistingRetireeLock_AndRejectDuplicateKey(bool ddl)
    {
        var seed = await SeedAsync(ddl);
        await using var first = databases.OpenContext(ddl);
        using var owner = new UnitOfWork(first);
        await owner.BeginTransactionAsync();
        await owner.LockRetireeEntitlementsAsync(seed.RetireeId);
        AddEntitlement(first, seed, 100);
        await owner.SaveChangesAsync();
        // Probe the actual SQL resource while held; this does not rely on a sleep or
        // assume that a command-interceptor callback proves the server is waiting.
        await using (var probe = databases.OpenContext(ddl))
        using (var probeUnit = new UnitOfWork(probe))
        {
            await probeUnit.BeginTransactionAsync();
            var resource = $"PensionMS:Entitlements:{seed.RetireeId}";
            var result = await probe.Database.SqlQuery<int>($"""
                DECLARE @result int;
                EXEC @result = sys.sp_getapplock @Resource={resource}, @LockMode='Exclusive',
                    @LockOwner='Transaction', @LockTimeout=0;
                SELECT @result AS [Value];
                """).ToListAsync();
            Assert.Equal(-1, Assert.Single(result));
            await probeUnit.RollbackAsync();
        }
        var attempted = new LockAttempt();
        async Task<int> CompeteAsync()
        {
            await using var second = databases.OpenContext(ddl, attempted);
            using var contender = new UnitOfWork(second);
            await contender.BeginTransactionAsync();
            try
            {
                await contender.LockRetireeEntitlementsAsync(seed.RetireeId);
                AddEntitlement(second, seed, 100);
                await contender.SaveChangesAsync();
                await contender.CommitAsync();
                return 0;
            }
            catch (DbUpdateException ex) when (ex.InnerException is SqlException sql)
            {
                await contender.RollbackAsync();
                return sql.Number;
            }
        }
        var competing = CompeteAsync();
        await attempted.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(competing.IsCompleted);
        await owner.CommitAsync();
        Assert.Equal(2601, await competing.WaitAsync(TimeSpan.FromSeconds(15)));
        await using var verify = databases.OpenContext(ddl);
        Assert.Single(await verify.FinancialEntitlements.Where(e => e.RetireeID == seed.RetireeId).ToListAsync());
    }

    [Theory]
    [InlineData(false, "none")]
    [InlineData(true, "none")]
    [InlineData(false, "entitlement")]
    [InlineData(true, "entitlement")]
    [InlineData(false, "link")]
    [InlineData(true, "link")]
    [InlineData(false, "outbox")]
    [InlineData(true, "outbox")]
    public async Task TwoFlushProtocol_PreservesOrRollsBackReviewHoldAuditAndOutbox(bool ddl, string failure)
    {
        var seed = await SeedAsync(ddl, withFile: true);
        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        http.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
            new[] { new Claim(ClaimTypes.NameIdentifier, seed.ActorId.ToString()) }, "اختبار"));
        var fault = new FailAfterSave(failure);
        async Task<int> ApplyProbeAsync(FailAfterSave injected)
        {
            int createdId = 0;
            await using (var db = databases.OpenContext(ddl,
                new AuditSaveChangesInterceptor(http, new AuditActorContext(new CurrentUserContext(http))), injected))
            using (var unit = new UnitOfWork(db))
            {
                await unit.BeginTransactionAsync();
                try
                {
                    await unit.LockRetireeEntitlementsAsync(seed.RetireeId);
                    var row = AddEntitlement(db, seed, 100);
                    await unit.SaveChangesAsync();
                    createdId = row.EntitlementID;
                    var item = await db.SettlementItems.FindAsync(seed.ItemId);
                    Link(db, item!, seed, createdId);
                    await unit.SaveChangesAsync();
                    await new ImmutableAuditService(db).LogAsync(seed.ActorId, "مستخدم اختبار", "S0Proof",
                        nameof(SettlementItem), seed.ItemId, null, "{}");
                    var notifications = new NotificationService(unit,
                        Mock.Of<IHubContext<NotificationHub, INotificationClient>>(), Mock.Of<IFileStorageService>(),
                        Mock.Of<IScopedPermissionResolver>());
                    await notifications.EnqueueAsync(new CreateNotificationDto
                    { UserID = seed.ActorId, ActorID = seed.ActorId, Title = "برهان", Message = "إشعار اختبار" });
                    await unit.SaveChangesAsync();
                    await unit.CommitAsync();
                }
                catch (ProofSaveException)
                {
                    await unit.RollbackAsync();
                }
            }
            return createdId;
        }
        var id = await ApplyProbeAsync(fault);
        Assert.Equal(failure != "none", fault.Triggered);
        await using var verify = databases.OpenContext(ddl);
        var committed = failure == "none";
        Assert.Equal(committed, await verify.FinancialEntitlements.AnyAsync(e => e.RetireeID == seed.RetireeId));
        var link = await verify.SettlementItems.Where(i => i.SettlementItemID == seed.ItemId)
            .Select(i => new { i.ExecutedAt, Effect = EF.Property<int?>(i, EntitlementProofContext.LinkProperty) }).SingleAsync();
        Assert.Equal(committed ? id : (int?)null, link.Effect);
        Assert.Equal(committed, link.ExecutedAt.HasValue);
        Assert.Equal(committed, await verify.FileReviewItems.AnyAsync(i => i.RetirementFileID == seed.FileId));
        Assert.Equal(committed, await verify.PensionSuspensions.AnyAsync(i => i.FileID == seed.FileId));
        Assert.Equal(committed, await verify.ImmutableAuditLogs.AnyAsync(a => a.ActorId == seed.ActorId));
        Assert.Equal(committed, await verify.AuditLogs.AnyAsync(a => a.UserID == seed.ActorId));
        Assert.Equal(committed, await verify.NotificationOutbox.AnyAsync(o => o.Notification.UserID == seed.ActorId));
        var file = await verify.RetirementFiles.SingleAsync(f => f.FileID == seed.FileId);
        Assert.Equal(committed ? FileReviewStatus.PendingReview : FileReviewStatus.Approved, file.ReviewStatus);
        if (!committed)
        {
            var retriedId = await ApplyProbeAsync(new FailAfterSave("none"));
            await using var retry = databases.OpenContext(ddl);
            Assert.Equal(retriedId, (await retry.FinancialEntitlements.SingleAsync(e => e.RetireeID == seed.RetireeId)).EntitlementID);
            Assert.Equal(retriedId, await retry.SettlementItems.Where(i => i.SettlementItemID == seed.ItemId)
                .Select(i => EF.Property<int?>(i, EntitlementProofContext.LinkProperty)).SingleAsync());
            Assert.Single(await retry.ImmutableAuditLogs.Where(a => a.ActorId == seed.ActorId).ToListAsync());
            Assert.Single(await retry.NotificationOutbox.Where(o => o.Notification.UserID == seed.ActorId).ToListAsync());
            Assert.Single(await retry.PensionSuspensions.Where(p => p.FileID == seed.FileId).ToListAsync());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task KnownSameDayApplicationOrder_IsRepresentable_AndEndedLatestDoesNotReviveEarlier(bool ddl)
    {
        var seed = await SeedAsync(ddl);
        await using var db = databases.OpenContext(ddl);
        using var unit = new UnitOfWork(db);
        await unit.BeginTransactionAsync();
        await unit.LockRetireeEntitlementsAsync(seed.RetireeId);
        var older = AddEntitlement(db, seed, 50m);
        older.EffectiveDate = seed.Day.AddDays(-1);
        await unit.SaveChangesAsync();
        var ids = new List<int>();
        // This sequence is explicit input, not inferred from CurrentRankID, IDs or query order.
        foreach (var amount in new[] { 100m, 200m, 300m })
        {
            var row = AddEntitlement(db, seed, amount);
            row.EndDate = seed.Day;
            await unit.SaveChangesAsync();
            ids.Add(row.EntitlementID);
        }
        await unit.CommitAsync();
        db.ChangeTracker.Clear();
        Assert.Equal(ids, await db.FinancialEntitlements.Where(e => e.RetireeID == seed.RetireeId && e.EffectiveDate == seed.Day)
            .OrderBy(e => e.EffectiveDate).ThenBy(e => e.EntitlementID).Select(e => e.EntitlementID).ToListAsync());
        async Task<FinancialEntitlement?> SelectAsync(DateTime day)
        {
            var latest = await db.FinancialEntitlements.AsNoTracking()
                .Where(e => e.RetireeID == seed.RetireeId && e.EffectiveDate <= day)
                .OrderByDescending(e => e.EffectiveDate).ThenByDescending(e => e.EntitlementID).FirstOrDefaultAsync();
            return latest?.EndDate is { } end && end.Date < day ? null : latest;
        }
        Assert.Equal(ids[^1], (await SelectAsync(seed.Day))!.EntitlementID);
        Assert.Null(await SelectAsync(seed.Day.AddDays(1)));
        Assert.Null(older.EndDate); // An overlap-first query could incorrectly revive this row.
    }

    private async Task<ProofSeed> SeedAsync(bool ddl, bool withFile = false)
    {
        await using var db = databases.OpenContext(ddl);
        return await ProofSeed.CreateAsync(db, withFile);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BranchingRankFacts_CanBeStoredWithoutImposingAnUnapprovedChainRule(bool ddl)
    {
        var seed = await SeedAsync(ddl);
        await using var db = databases.OpenContext(ddl);
        var firstRank = new Rank { RankName = "فرع أول " + seed.Number, RankLevel = 9, BaseSalary = 200 };
        var secondRank = new Rank { RankName = "فرع ثان " + seed.Number, RankLevel = 10, BaseSalary = 300 };
        var first = await db.SettlementItems.FindAsync(seed.ItemId);
        first!.ProcessedRank = firstRank;
        var second = AddItem(db, seed);
        second.ProcessedRank = secondRank;
        await db.SaveChangesAsync();
        using var unit = new UnitOfWork(db);
        await unit.BeginTransactionAsync();
        await unit.LockRetireeEntitlementsAsync(seed.RetireeId);
        // Prescribed test input only. SQL storing either order does not establish
        // which order the business writer should choose for these branching facts.
        var application = new[] { second, first };
        var effects = new List<int>();
        foreach (var item in application)
        {
            var effect = AddEntitlement(db, seed, item.ProcessedRank.BaseSalary);
            db.Entry(effect).Property<int?>(EntitlementProofContext.RankProperty).CurrentValue = item.ProcessedRankID;
            await unit.SaveChangesAsync();
            Link(db, item, seed, effect.EntitlementID);
            await unit.SaveChangesAsync();
            effects.Add(effect.EntitlementID);
        }
        await unit.CommitAsync();
        db.ChangeTracker.Clear();
        var facts = await db.SettlementItems.AsNoTracking().Where(i => i.RetireeID == seed.RetireeId)
            .OrderBy(i => i.SettlementItemID)
            .Select(i => new { i.SettlementItemID, i.CurrentRankID, i.ProcessedRankID,
                Effect = EF.Property<int?>(i, EntitlementProofContext.LinkProperty) }).ToListAsync();
        Assert.Equal(2, facts.Count);
        Assert.All(facts, i => Assert.Equal(seed.RankId, i.CurrentRankID));
        Assert.Equal(2, facts.Select(i => i.ProcessedRankID).Distinct().Count());
        Assert.Equal(effects[0], facts.Single(i => i.SettlementItemID == second.SettlementItemID).Effect);
        Assert.Equal(effects[1], facts.Single(i => i.SettlementItemID == first.SettlementItemID).Effect);
        Assert.Equal(effects, await db.FinancialEntitlements.Where(e => e.RetireeID == seed.RetireeId)
            .OrderBy(e => e.EffectiveDate).ThenBy(e => e.EntitlementID).Select(e => e.EntitlementID).ToListAsync());
    }

    private static FinancialEntitlement AddEntitlement(EntitlementProofContext db, ProofSeed seed, decimal amount)
    {
        var row = new FinancialEntitlement { RetireeID = seed.RetireeId, Amount = amount, EffectiveDate = seed.Day };
        db.Add(row);
        db.Entry(row).Property<int?>(EntitlementProofContext.RankProperty).CurrentValue = seed.RankId;
        return row;
    }

    private static SettlementItem AddItem(PensionDbContext db, ProofSeed seed)
    {
        var item = new SettlementItem { RetireeID = seed.RetireeId, BatchID = seed.BatchId,
            CurrentRankID = seed.RankId, ProcessedRankID = seed.RankId, MilitaryNumber = seed.Number };
        db.Add(item);
        return item;
    }

    private static void Link(EntitlementProofContext db, SettlementItem item, ProofSeed seed, int entitlementId)
    {
        item.ExecutedAt = seed.ExecutedAt;
        item.ExecutedByUserID = seed.ActorId;
        db.Entry(item).Property<int?>(EntitlementProofContext.LinkProperty).CurrentValue = entitlementId;
    }

    private sealed class ProofSaveException : Exception;

    private sealed class FailAfterSave(string stage) : SaveChangesInterceptor
    {
        public bool Triggered { get; private set; }
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default)
        {
            var db = eventData.Context!;
            var shouldFail = stage switch
            {
                "entitlement" => db.ChangeTracker.Entries<FinancialEntitlement>().Any(e => e.Entity.EntitlementID > 0),
                "link" => db.ChangeTracker.Entries<SettlementItem>().Any(e => e.Property<int?>(EntitlementProofContext.LinkProperty).CurrentValue.HasValue),
                "outbox" => db.ChangeTracker.Entries<NotificationOutbox>().Any(),
                _ => false
            };
            if (shouldFail) { Triggered = true; throw new ProofSaveException(); }
            return base.SavedChangesAsync(eventData, result, cancellationToken);
        }
    }

    private sealed class LockAttempt : DbCommandInterceptor
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(System.Data.Common.DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("sp_getapplock", StringComparison.Ordinal)) Started.TrySetResult();
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}

// Retain the original S0 comparison independently of the production schema added in S1.
public sealed class EntitlementProofContext(DbContextOptions<PensionDbContext> options) : LegacyEntitlementContext(options)
{
    public const string RankProperty = "RankID";
    public const string LinkProperty = "FinancialEntitlementID";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        var entitlement = modelBuilder.Entity<FinancialEntitlement>();
        entitlement.Property<int?>(RankProperty);
        entitlement.HasOne(e => e.Rank).WithMany().HasForeignKey(RankProperty)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_Proof_Entitlement_Rank");
        entitlement.HasAlternateKey(e => new { e.EntitlementID, e.RetireeID }).HasName("AK_Proof_Entitlement_Retiree");
        entitlement.HasIndex(nameof(FinancialEntitlement.RetireeID), nameof(FinancialEntitlement.EffectiveDate), RankProperty, nameof(FinancialEntitlement.Amount))
            .IsUnique().HasFilter("[RankID] IS NOT NULL").HasDatabaseName("UX_Proof_Entitlement_Key");
        entitlement.ToTable(t => t.HasCheckConstraint("CK_Proof_Entitlement_CompleteDay",
            "[RankID] IS NULL OR ([EffectiveDate] = CONVERT(date, [EffectiveDate]) AND [Amount] > 0)"));
        var item = modelBuilder.Entity<SettlementItem>();
        item.Property<int?>(LinkProperty);
        item.HasOne<FinancialEntitlement>().WithMany().HasForeignKey(LinkProperty, nameof(SettlementItem.RetireeID))
            .HasPrincipalKey(nameof(FinancialEntitlement.EntitlementID), nameof(FinancialEntitlement.RetireeID))
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_Proof_Settlement_Entitlement");
        item.HasIndex(LinkProperty).IsUnique().HasFilter("[FinancialEntitlementID] IS NOT NULL")
            .HasDatabaseName("UX_Proof_Settlement_Entitlement");
        item.ToTable(t => t.HasCheckConstraint("CK_Proof_Settlement_Link",
            "[FinancialEntitlementID] IS NULL OR ([RetireeID] IS NOT NULL AND [ExecutedAt] IS NOT NULL AND [ExecutedByUserID] IS NOT NULL)"));
    }
}

public sealed class FinancialEntitlementProofDatabases : IAsyncLifetime
{
    private readonly SqlTestDatabase _ef = new();
    private readonly SqlTestDatabase _ddl = new();
    private ProofLegacy? _efLegacy;
    private ProofLegacy? _ddlLegacy;

    public EntitlementProofContext OpenContext(bool ddl, params IInterceptor[] interceptors) =>
        (ddl ? _ddl : _ef).OpenContext(options => new EntitlementProofContext(options), interceptors);
    public ProofLegacy Legacy(bool ddl) => (ddl ? _ddlLegacy : _efLegacy)!;

    public async Task InitializeAsync()
    {
        try
        {
            await _ef.InitializeAsync(options => new LegacyEntitlementContext(options));
            await _ddl.InitializeAsync(options => new LegacyEntitlementContext(options));
            _efLegacy = await SeedLegacyAsync(_ef);
            _ddlLegacy = await SeedLegacyAsync(_ddl);
            await using var candidate = OpenContext(false);
            await using var original = _ef.OpenContext(options => new LegacyEntitlementContext(options));
            var model = candidate.GetService<IDesignTimeModel>().Model;
            var operations = candidate.GetService<IMigrationsModelDiffer>().GetDifferences(
                original.GetService<IDesignTimeModel>().Model.GetRelationalModel(), model.GetRelationalModel());
            foreach (var command in candidate.GetService<IMigrationsSqlGenerator>().Generate(operations, model))
                await candidate.Database.ExecuteSqlRawAsync(command.CommandText);
            await using var manual = _ddl.OpenContext(options => new LegacyEntitlementContext(options));
            // Independent candidate DDL, deliberately not generated by EF and not a rollout artifact.
            for (var attempt = 0; attempt < 2; attempt++)
            {
                // SQL compiles references to new columns before executing a batch.
                await manual.Database.ExecuteSqlRawAsync(CandidateColumns);
                await manual.Database.ExecuteSqlRawAsync(CandidateDdl);
            }
        }
        catch { await DisposeAsync(); throw; }
    }

    public async Task DisposeAsync()
    {
        try { await _ef.DisposeAsync(); }
        finally { await _ddl.DisposeAsync(); }
    }

    private static async Task<ProofLegacy> SeedLegacyAsync(SqlTestDatabase database)
    {
        await using var db = database.OpenContext(options => new LegacyEntitlementContext(options));
        var seed = await ProofSeed.CreateAsync(db, false);
        var effect = new FinancialEntitlement { RetireeID = seed.RetireeId, Amount = 4321.25m,
            EffectiveDate = seed.Day.AddHours(13), Notes = "تاريخ صناعي ناقص الرتبة" };
        db.Add(effect);
        var item = await db.SettlementItems.FindAsync(seed.ItemId);
        item!.ExecutedAt = seed.ExecutedAt;
        item.ExecutedByUserID = seed.ActorId;
        await db.SaveChangesAsync();
        return new(seed, effect.EntitlementID, effect.EffectiveDate, effect.Amount, effect.RowVersion!,
            item.SettlementItemID, item.ExecutedAt.Value, item.RowVersion!);
    }

    private const string CandidateColumns = """
        IF COL_LENGTH('dbo.FinancialEntitlements', 'RankID') IS NULL
            ALTER TABLE dbo.FinancialEntitlements ADD RankID int NULL;
        IF COL_LENGTH('dbo.SettlementItems', 'FinancialEntitlementID') IS NULL
            ALTER TABLE dbo.SettlementItems ADD FinancialEntitlementID int NULL;
        """;

    private const string CandidateDdl = """
        IF OBJECT_ID('dbo.AK_Proof_Entitlement_Retiree', 'UQ') IS NULL
            ALTER TABLE dbo.FinancialEntitlements ADD CONSTRAINT AK_Proof_Entitlement_Retiree UNIQUE (EntitlementID, RetireeID);
        IF OBJECT_ID('dbo.FK_Proof_Entitlement_Rank', 'F') IS NULL
            ALTER TABLE dbo.FinancialEntitlements WITH CHECK ADD CONSTRAINT FK_Proof_Entitlement_Rank FOREIGN KEY (RankID) REFERENCES dbo.Ranks(RankID) ON DELETE NO ACTION;
        IF OBJECT_ID('dbo.FK_Proof_Settlement_Entitlement', 'F') IS NULL
            ALTER TABLE dbo.SettlementItems WITH CHECK ADD CONSTRAINT FK_Proof_Settlement_Entitlement FOREIGN KEY (FinancialEntitlementID, RetireeID) REFERENCES dbo.FinancialEntitlements(EntitlementID, RetireeID) ON DELETE NO ACTION;
        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.SettlementItems') AND name = 'UX_Proof_Settlement_Entitlement')
            CREATE UNIQUE INDEX UX_Proof_Settlement_Entitlement ON dbo.SettlementItems(FinancialEntitlementID) WHERE FinancialEntitlementID IS NOT NULL;
        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.FinancialEntitlements') AND name = 'UX_Proof_Entitlement_Key')
            CREATE UNIQUE INDEX UX_Proof_Entitlement_Key ON dbo.FinancialEntitlements(RetireeID, EffectiveDate, RankID, Amount) WHERE RankID IS NOT NULL;
        IF OBJECT_ID('dbo.CK_Proof_Settlement_Link', 'C') IS NULL
            ALTER TABLE dbo.SettlementItems WITH CHECK ADD CONSTRAINT CK_Proof_Settlement_Link CHECK (FinancialEntitlementID IS NULL OR (RetireeID IS NOT NULL AND ExecutedAt IS NOT NULL AND ExecutedByUserID IS NOT NULL));
        IF OBJECT_ID('dbo.CK_Proof_Entitlement_CompleteDay', 'C') IS NULL
            ALTER TABLE dbo.FinancialEntitlements WITH CHECK ADD CONSTRAINT CK_Proof_Entitlement_CompleteDay CHECK (RankID IS NULL OR (EffectiveDate = CONVERT(date, EffectiveDate) AND Amount > 0));
        """;
}

public sealed record ProofLegacy(ProofSeed Seed, int EntitlementId, DateTime EffectiveDate, decimal Amount,
    byte[] RowVersion, int ItemId, DateTime Execution, byte[] ItemVersion);

public sealed record ProofSeed(int RetireeId, int OtherRetireeId, int ActorId, int RankId, int BatchId,
    int ItemId, int? FileId, string Number)
{
    public DateTime Day => new(2026, 11, 4);
    public DateTime ExecutedAt => new(2026, 11, 4, 8, 0, 0, DateTimeKind.Utc);

    public static async Task<ProofSeed> CreateAsync(PensionDbContext db, bool withFile)
    {
        var number = Guid.NewGuid().ToString("N")[..12];
        var actor = new User { Username = number, FullName = "مستخدم برهان", PasswordHash = "synthetic" };
        var batch = new MinistryApprovalBatch { ImportedByUser = actor };
        Retiree Retiree(string suffix) => new() { FullName = "متقاعد برهان", MilitaryNumber = number + suffix,
            NationalID = number + suffix, ApprovalItem = new MinistryApprovalItem { Batch = batch,
                FullName = "إحالة اختبار", MilitaryNumber = number + suffix, IsProcessed = true } };
        var retiree = Retiree("1");
        var other = Retiree("2");
        var rank = new Rank { RankName = "رتبة برهان " + number, RankLevel = 8, BaseSalary = 100 };
        var settlements = new SettlementsBatch { CreatedByUser = actor, Status = "Test" };
        var item = new SettlementItem { Retiree = retiree, MilitaryNumber = retiree.MilitaryNumber,
            CurrentRank = rank, ProcessedRank = rank, Batch = settlements };
        db.AddRange(item, other);
        RetirementFile? file = null;
        if (withFile)
        {
            file = new RetirementFile { Retiree = retiree, FileNumber = number,
                PensionBranch = new PensionFundBranch { BranchName = "فرع اختبار " + number },
                StatusID = FileStatusConstants.Active, ReviewStatus = FileReviewStatus.Approved };
            db.Add(file);
        }
        await db.SaveChangesAsync();
        return new(retiree.RetireeID, other.RetireeID, actor.UserID, rank.RankID, settlements.BatchID,
            item.SettlementItemID, file?.FileID, retiree.MilitaryNumber!);
    }
}
