using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Moq;
using PensionMS.Core.Constants;
using PensionMS.Core.DTOs.Settlements;
using PensionMS.Core.Entities;
using PensionMS.Core.Interfaces;
using PensionMS.Core.Interfaces.Accounting;
using PensionMS.Infrastructure.Data;
using PensionMS.Infrastructure.Repositories;
using PensionMS.Infrastructure.Services.Settlements;

namespace PensionMS.IntegrationTests;

public class SettlementTransactionSqlTests(SqlTestDatabase database) : IClassFixture<SqlTestDatabase>
{
    private static SettlementService Service(IUnitOfWork uow, PensionDbContext db, IImmutableAuditService? audit = null) =>
        new(uow, new SettlementRepository(db), Mock.Of<IFinancialEntitlementService>(), Mock.Of<INotificationService>(),
            Mock.Of<IJournalEntryService>(), audit ?? Mock.Of<IImmutableAuditService>(),
            new MemoryCache(new MemoryCacheOptions()), Mock.Of<IMissingDocumentService>(),
            new PensionMS.Infrastructure.Reporting.Exporters.ExcelReportExporter(
                new PensionMS.Infrastructure.Reporting.Exporters.ExcelReportTemplate()), PensionMS.Testing.TestPensionAccess.All(uow));

    [Fact]
    public async Task DecisionCreation_RollsBackIdentityLinks_AndAllowsRetry()
    {
        int batchId, itemId, userId;
        await using (var db = database.OpenContext())
        {
            var user = new User { Username = "decision-tx", FullName = "اختبار", PasswordHash = "test" };
            var rank = new Rank { RankName = "اختبار", BaseSalary = 500 };
            var batch = new SettlementsBatch { BatchNumber = "decision-tx", CreatedByUser = user,
                Status = BatchStatusConstants.Imported, TotalCount = 1, TotalAmount = 500 };
            var item = new SettlementItem { Batch = batch, CreatedByUser = user, FullName = "اختبار", CurrentRank = rank, ProcessedRank = rank };
            db.Add(item);
            await db.SaveChangesAsync();
            (batchId, itemId, userId) = (batch.BatchID, item.SettlementItemID, user.UserID);
        }
        var dto = new CreateSettlementDecisionDto { DecisionNumber = "decision-tx", ItemIDs = new List<int> { itemId } };
        await using (var db = database.OpenContext(new FailSecondSave()))
        using (var uow = new UnitOfWork(db))
            await Assert.ThrowsAsync<InvalidOperationException>(() => Service(uow, db).CreateDecisionAsync(batchId, dto, userId));
        await using (var db = database.OpenContext())
        using (var uow = new UnitOfWork(db))
        {
            Assert.Empty(await db.SettlementDecisions.ToListAsync());
            Assert.Null((await db.SettlementItems.FindAsync(itemId))!.DecisionID);
            var created = await Service(uow, db).CreateDecisionAsync(batchId, dto, userId);
            Assert.True(created.IsSuccess, created.Message);
            Assert.Equal(created.Data!.DecisionID, (await db.SettlementItems.FindAsync(itemId))!.DecisionID);
            Assert.Equal(1, (await db.SettlementsBatches.FindAsync(batchId))!.TotalCount);
            Assert.Equal(500m, (await db.SettlementsBatches.FindAsync(batchId))!.TotalAmount);
        }
    }

    private sealed class FailSecondSave : SaveChangesInterceptor
    {
        private int _count;
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default) => ++_count == 2
                ? throw new InvalidOperationException("فشل اختباري") : new(result);
    }
}
