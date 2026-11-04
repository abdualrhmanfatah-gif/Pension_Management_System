using Microsoft.EntityFrameworkCore;

namespace PensionMS.IntegrationTests;

public class SettlementExecutionSqlTests(SqlTestDatabase database) : IClassFixture<SqlTestDatabase>
{
    [Fact]
    public async Task RolloutScript_IsRepeatable_AndKeepsExecutionIntegrity()
    {
        var script = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "scripts", "settlement-execution.sql"));
        await using var db = database.OpenContext();

        await db.Database.ExecuteSqlRawAsync(script);
        await db.Database.ExecuteSqlRawAsync(script);

        var metadata = await db.Database.SqlQueryRaw<MetadataRow>("""
            SELECT
                CONVERT(int, (SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.SettlementItems') AND name = N'ExecutedAt')) AS [ExecutedAtColumn],
                CONVERT(int, (SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.SettlementItems') AND name = N'ExecutedByUserID')) AS [ExecutedByColumn],
                CONVERT(int, (SELECT COUNT(*) FROM sys.check_constraints WHERE name = N'CK_SettlementItems_Execution')) AS [CheckConstraint],
                CONVERT(int, (SELECT COUNT(*) FROM sys.foreign_keys WHERE name = N'FK_SettlementItems_Users_ExecutedByUserID')) AS [ForeignKey]
            """).SingleAsync();

        Assert.Equal(1, metadata.ExecutedAtColumn);
        Assert.Equal(1, metadata.ExecutedByColumn);
        Assert.Equal(1, metadata.CheckConstraint);
        Assert.Equal(1, metadata.ForeignKey);
    }

    private sealed class MetadataRow
    {
        public int ExecutedAtColumn { get; set; }
        public int ExecutedByColumn { get; set; }
        public int CheckConstraint { get; set; }
        public int ForeignKey { get; set; }
    }
}
