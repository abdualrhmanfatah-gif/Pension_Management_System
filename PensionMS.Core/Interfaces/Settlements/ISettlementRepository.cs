using PensionMS.Core.DTOs.Common;
using PensionMS.Core.DTOs.Settlements;
using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Settlements;

namespace PensionMS.Core.Interfaces;

public interface ISettlementRepository
{
    Task<List<SettlementBatchListDto>> GetAllBatchesAsync();
    Task<SettlementBatchListDto?> GetBatchByIdAsync(int id);
    Task<bool> IsBatchNumberExistsAsync(string batchNumber);
    
    Task<List<SettlementDecisionDto>> GetAllDecisionsAsync();
    Task<PagedResult<SettlementDecisionDto>> GetDecisionsPagedAsync(int page, int pageSize, string? searchTerm = null);
    Task<SettlementDecisionDto?> GetDecisionByIdAsync(int decisionId);
    Task<List<SettlementDecisionDto>> GetBatchDecisionsAsync(int batchId);
    
    Task<List<SettlementItemDto>> GetBatchItemsAsync(int batchId);
    Task<List<SettlementItemDto>> GetDecisionItemsAsync(int decisionId);
    Task<PagedResult<SettlementItemDto>> GetDecisionItemsPagedAsync(int decisionId, int page, int pageSize, string? searchTerm = null);
    Task<List<SettlementItemDto>> GetByRetireeIdAsync(int retireeId);
    
    Task<List<SettlementItem>> GetItemsByDecisionIdAsync(int decisionId);
    
}
