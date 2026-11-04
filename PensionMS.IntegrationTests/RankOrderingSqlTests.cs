using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Moq;
using PensionMS.Core.Entities;
using PensionMS.Core.Interfaces;
using PensionMS.Infrastructure.Repositories;
using PensionMS.Infrastructure.Services.Administration;
using PensionMS.Infrastructure.Services.HR;
using PensionMS.Testing;

namespace PensionMS.IntegrationTests;

// لكل حالة قاعدة مستقلة؛ بعضها يحذف رتبة أو يضيف مشغّل فشل اختباريًا.
public class RankOrderingSqlTests : IAsyncLifetime
{
    private readonly SqlTestDatabase _database = new();
    private static readonly int[] ApprovedIds = [11, 12, 13, 14, 15, 16, 17, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10];

    public Task InitializeAsync() => _database.InitializeAsync();
    public Task DisposeAsync() => _database.DisposeAsync();

    [Fact]
    public async Task SeedAndExistingReaders_ReturnApprovedOrderWithOriginalIdentities()
    {
        await using var db = _database.OpenContext();
        var ranks = await db.Ranks.AsNoTracking().OrderBy(r => r.RankLevel).ToListAsync();
        Assert.Equal(ApprovedIds, ranks.Select(r => r.RankID));
        Assert.Equal(Enumerable.Range(1, 17), ranks.Select(r => r.RankLevel));
        Assert.Equal("ملازم ثاني", ranks.Single(r => r.RankID == 1).RankName);

        using var unit = new UnitOfWork(db);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var administration = await new RankService(unit, Mock.Of<IImmutableAuditService>()).GetAllAsync();
        var hr = await new HrReferenceDataService(unit).GetRanksAsync();
        var lookups = await new LookupService(unit, TestPensionAccess.All(unit), cache).GetRanksAsync();

        Assert.True(hr.IsSuccess);
        Assert.True(lookups.IsSuccess);
        Assert.Equal(ApprovedIds, administration.Select(r => r.RankID));
        Assert.Equal(ApprovedIds, hr.Data!.Select(r => r.RankID));
        Assert.Equal(ApprovedIds, lookups.Data!.Select(r => r.Id));
        Assert.Equal(ranks.Select(r => r.RankName), lookups.Data!.Select(r => r.Name));
    }

    [Fact]
    public async Task CorrectionAndRetry_PreserveOtherColumnsRowsAndPensionLinks()
    {
        await LegacyLevelsAsync();
        int fileId, approvalId, itemId;
        await using (var db = _database.OpenContext())
        {
            var suffix = Guid.NewGuid().ToString("N")[..16];
            var actor = new User { Username = suffix, FullName = "مستخدم اختباري", PasswordHash = "test" };
            var retiree = new Retiree
            {
                FullName = "متقاعد اختباري", NationalID = suffix, MilitaryNumber = suffix,
                ApprovalItem = new MinistryApprovalItem
                {
                    FullName = "متقاعد اختباري", RankID = 1, Salary = 90000, IsProcessed = true,
                    Batch = new MinistryApprovalBatch { ImportedByUser = actor }
                }
            };
            var file = new RetirementFile
            {
                FileNumber = suffix, Retiree = retiree, RankID = 11,
                PensionBranch = new PensionFundBranch { BranchName = suffix, IsActive = true }
            };
            var item = new SettlementItem
            {
                Batch = new SettlementsBatch { BatchNumber = suffix, CreatedByUser = actor },
                ApprovalItem = retiree.ApprovalItem, Retiree = retiree,
                CurrentRankID = 1, ProcessedRankID = 11, CreatedByUser = actor
            };
            db.AddRange(file, item, new Rank
                { RankName = "رتبة اختبارية خارج التصحيح", RankLevel = 999, BaseSalary = 123 });
            await db.SaveChangesAsync();
            (fileId, approvalId, itemId) = (file.FileID, retiree.ApprovalItemID, item.SettlementItemID);
        }
        var before = await ReadRanksAsync();
        var script = await ScriptAsync();
        await ExecuteAsync(script);
        var corrected = await ReadRanksAsync();
        AssertApproved(corrected);
        Assert.Equal(before.Select(OtherColumns), corrected.Select(OtherColumns));
        var extra = before.Single(r => !ApprovedIds.Contains(r.Id));
        Assert.Equal(extra, corrected.Single(r => r.Id == extra.Id));

        await ExecuteAsync(script);
        Assert.Equal(corrected, await ReadRanksAsync());
        await using var verify = _database.OpenContext();
        Assert.Equal(11, (await verify.RetirementFiles.SingleAsync(f => f.FileID == fileId)).RankID);
        var approval = await verify.MinistryApprovalItems.SingleAsync(a => a.ApprovalItemID == approvalId);
        Assert.Equal(1, approval.RankID);
        Assert.Equal(90000m, approval.Salary);
        var settlement = await verify.SettlementItems.SingleAsync(i => i.SettlementItemID == itemId);
        Assert.Equal(1, settlement.CurrentRankID);
        Assert.Equal(11, settlement.ProcessedRankID);
        Assert.Equal(approvalId, settlement.ApprovalItemID);
    }

    [Fact]
    public async Task MissingApprovedRank_RejectsBeforeChangingAnyRow()
    {
        await LegacyLevelsAsync();
        await using (var db = _database.OpenContext())
            await db.Database.ExecuteSqlRawAsync("DELETE FROM [dbo].[Ranks] WHERE [RankID] = 10;");
        var before = await ReadRanksAsync();
        var script = await ScriptAsync();

        var error = await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync(script));

        Assert.Equal(50001, error.Number);
        Assert.Equal(before, await ReadRanksAsync());
    }

    [Fact]
    public async Task FailureDuringUpdate_RollsBackAllRankChanges()
    {
        await LegacyLevelsAsync();
        var before = await ReadRanksAsync();
        await using (var db = _database.OpenContext())
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TRIGGER [dbo].[RankOrderTestFailure] ON [dbo].[Ranks] AFTER UPDATE AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 50002, N'فشل اختباري أثناء تصحيح الرتب', 1;
                END;
                """);
        var script = await ScriptAsync();

        var error = await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync(script));

        Assert.Equal(50002, error.Number);
        Assert.Equal(before, await ReadRanksAsync());
    }

    [Fact]
    public async Task ConcurrentCorrections_WaitForDatabaseLockAndFinishWithApprovedOrder()
    {
        await LegacyLevelsAsync();
        var script = await ScriptAsync();
        await using var blocker = _database.OpenContext();
        await using var first = _database.OpenContext();
        await using var second = _database.OpenContext();
        await blocker.Database.BeginTransactionAsync();
        await blocker.Database.ExecuteSqlRawAsync("""
            SELECT [RankID] FROM [dbo].[Ranks] WITH (UPDLOCK, HOLDLOCK) WHERE [RankID] = 1;
            """);
        await Task.WhenAll(first.Database.OpenConnectionAsync(), second.Database.OpenConnectionAsync());
        var firstId = ((SqlConnection)first.Database.GetDbConnection()).ServerProcessId;
        var secondId = ((SqlConnection)second.Database.GetDbConnection()).ServerProcessId;
        var firstRun = first.Database.ExecuteSqlRawAsync(script);
        var secondRun = second.Database.ExecuteSqlRawAsync(script);
        try
        {
            await using var observer = _database.OpenContext();
            var timeout = DateTime.UtcNow.AddSeconds(15);
            var waiting = 0;
            while (DateTime.UtcNow < timeout)
            {
                waiting = await observer.Database.SqlQuery<int>($"""
                    SELECT COUNT(*) AS [Value] FROM sys.dm_exec_requests
                    WHERE session_id IN ({firstId}, {secondId}) AND wait_type LIKE 'LCK_M_%'
                    """).SingleAsync();
                if (waiting == 2) break;
                await Task.Delay(25);
            }
            Assert.Equal(2, waiting);
        }
        finally
        {
            await blocker.Database.RollbackTransactionAsync();
            await Task.WhenAll(firstRun, secondRun);
        }
        AssertApproved(await ReadRanksAsync());
    }

    private async Task LegacyLevelsAsync()
    {
        await using var db = _database.OpenContext();
        await db.Database.ExecuteSqlRawAsync("UPDATE [dbo].[Ranks] SET [RankLevel] = [RankID];");
    }

    private static Task<string> ScriptAsync() => File.ReadAllTextAsync(
        Path.Combine(AppContext.BaseDirectory, "scripts", "rank-level-order-correction.sql"));

    private async Task ExecuteAsync(string script)
    {
        await using var db = _database.OpenContext();
        await db.Database.ExecuteSqlRawAsync(script);
    }

    private async Task<List<RankState>> ReadRanksAsync()
    {
        await using var db = _database.OpenContext();
        return await db.Ranks.AsNoTracking().OrderBy(r => r.RankID).Select(r => new RankState(
            r.RankID, r.RankName, r.RankLevel, r.BaseSalary, r.CreatedAt, r.UpdatedAt)).ToListAsync();
    }

    private static void AssertApproved(List<RankState> ranks)
    {
        var approved = ranks.Where(r => ApprovedIds.Contains(r.Id)).OrderBy(r => r.Level).ToList();
        Assert.Equal(ApprovedIds, approved.Select(r => r.Id));
        Assert.Equal(Enumerable.Range(1, 17), approved.Select(r => r.Level));
    }

    private static object OtherColumns(RankState rank) =>
        new { rank.Id, rank.Name, rank.Salary, rank.CreatedAt, rank.UpdatedAt };

    private sealed record RankState(int Id, string Name, int Level, decimal Salary, DateTime CreatedAt, DateTime? UpdatedAt);
}
