using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using PensionMS.Core.Constants;
using PensionMS.Core.DTOs.Common;
using PensionMS.Core.DTOs.Documents;
using PensionMS.Core.DTOs.Retirees;
using PensionMS.Core.Entities;
using PensionMS.Core.Interfaces;
using PensionMS.Core.Helpers;
using PensionMS.Core.Rules.RetirementFiles;
using PensionMS.Core.Rules.Entitlements;
using PensionMS.Core.Time;
using PensionMS.Infrastructure.Services.Pension.Entitlements;

namespace PensionMS.Infrastructure.Services.Pension.Beneficiaries;

public class RetireeService : IRetireeService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IAccessiblePensionRepository _access;
    private readonly IFileStorageService _fileStorage;
    private readonly IDocumentService _documentService;
    private readonly IMissingDocumentService _missingDocumentService;
    private readonly ILogger<RetireeService> _logger;
    private readonly IMemoryCache _cache;

    private const string RetireeCachePrefix = "retiree_";
    private const string FileCachePrefix = "retirement_file_";

    public RetireeService(
        IUnitOfWork unitOfWork, 
        IFileStorageService fileStorage, 
        IDocumentService documentService,
        IMissingDocumentService missingDocumentService,
        ILogger<RetireeService> logger,
        IMemoryCache cache, IAccessiblePensionRepository access)
    {
        _access = access;
        _unitOfWork = unitOfWork;
        _fileStorage = fileStorage;
        _documentService = documentService;
        _missingDocumentService = missingDocumentService;
        _logger = logger;
        _cache = cache;
    }

    public async Task<ApiResponse<RetireeDto>> GetByIdAsync(int id)
    {
        var queries = await _access.ForCurrentOperationAsync();
        var retiree = await _unitOfWork.Retirees.Query()
            .IgnoreQueryFilters()
            .Include(r => r.SocialStatus)
            .Include(r => r.HealthStatus)
            .Include(r => r.ApprovalItem)
                .ThenInclude(a => a.Category)
            .Include(r => r.ApprovalItem)
                .ThenInclude(a => a.Rank)
            .FirstOrDefaultAsync(r => r.RetireeID == id && !r.IsDeleted);

        if (retiree == null)
            return ApiResponse<RetireeDto>.Fail("المتقاعد غير موجود");

        return ApiResponse<RetireeDto>.Success(MapToDto(retiree));
    }

    public async Task<ApiResponse<PagedResult<RetireeListDto>>> GetAllAsync(int page, int pageSize, string? search = null, SocialResearchQueryDto? filters = null)
    {
        var queries = await _access.ForCurrentOperationAsync();
        var query = _unitOfWork.Retirees.Query()
            .AsNoTracking()
            .Include(r => r.SocialStatus)
            .Include(r => r.HealthStatus)
            .Include(r => r.ApprovalItem)
                .ThenInclude(a => a.Rank)
            .Include(r => r.ApprovalItem)
                .ThenInclude(a => a.Category)
            .Include(r => r.RetirementFiles.Where(f => queries.Scope.AllBranches || queries.Scope.BranchIds.Contains(f.PensionBranchID)))
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var trimmed = search.Trim();
            var normalizedDigits = StringHelpers.NormalizeDigits(trimmed);
            query = query.Where(r =>
                r.FullName.Contains(trimmed) ||
                r.NationalID.Contains(trimmed) ||
                r.NationalID.Contains(normalizedDigits) ||
                (r.MilitaryNumber != null && (r.MilitaryNumber.Contains(trimmed) || r.MilitaryNumber.Contains(normalizedDigits))));
        }

        if (filters != null)
        {
            if (filters.SocialStatusId.HasValue)
                query = query.Where(r => r.SocialStatusID == filters.SocialStatusId);
            if (filters.HealthStatusId.HasValue)
                query = query.Where(r => r.HealthStatusID == filters.HealthStatusId);
            if (filters.IsAlive.HasValue)
                query = query.Where(r => r.IsAlive == filters.IsAlive);
            if (!string.IsNullOrWhiteSpace(filters.Governorate))
                query = query.Where(r => r.Governorate == filters.Governorate);
            if (!string.IsNullOrWhiteSpace(filters.City))
                query = query.Where(r => r.City == filters.City);
            if (filters.CategoryId.HasValue)
                query = query.Where(r => r.ApprovalItem.CategoryID == filters.CategoryId);
            if (filters.RankId.HasValue)
                query = query.Where(r => r.ApprovalItem.RankID == filters.RankId);
            if (filters.Gender.HasValue)
                query = query.Where(r => r.Gender == filters.Gender);
            if (filters.HasFiles.HasValue && filters.HasFiles.Value)
                query = query.Where(r => r.RetirementFiles.Any(f => queries.Scope.AllBranches || queries.Scope.BranchIds.Contains(f.PensionBranchID)));
            if (filters.IsProcessed.HasValue)
                query = query.Where(r => r.ApprovalItem != null && !r.ApprovalItem.IsDeleted && r.ApprovalItem.IsProcessed == filters.IsProcessed.Value);
            if (filters.HasSettlements.HasValue)
            {
                var visibleItems = queries.Query(_unitOfWork.SettlementItems).Select(i => i.SettlementItemID);
                if (filters.HasSettlements.Value)
                    query = query.Where(r => r.SettlementItems.Any(i => visibleItems.Contains(i.SettlementItemID)));
                else
                    query = query.Where(r => !r.SettlementItems.Any(i => visibleItems.Contains(i.SettlementItemID)));
            }
            if (!string.IsNullOrWhiteSpace(filters.UnitName))
                query = query.Where(r => r.ApprovalItem != null && r.ApprovalItem.UnitName == filters.UnitName);
            if (filters.RetirementDateFrom.HasValue)
                query = query.Where(r => r.ApprovalItem.RetirementDate >= filters.RetirementDateFrom);
            if (filters.RetirementDateTo.HasValue)
                query = query.Where(r => r.ApprovalItem.RetirementDate <= filters.RetirementDateTo);
        }

        var total = await query.CountAsync();
        var retirees = await query
            .OrderByDescending(r => r.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var items = retirees.Select(r =>
        {
            var visibleFiles = r.RetirementFiles.Where(f => !f.IsDeleted &&
                (queries.Scope.AllBranches || queries.Scope.BranchIds.Contains(f.PensionBranchID))).ToList();
            return new RetireeListDto
            {
                RetireeID = r.RetireeID,
                NationalID = r.NationalID,
                FullName = r.FullName,
                MilitaryNumber = r.MilitaryNumber,
                LinkNumber = r.LinkNumber,
                Phone = r.Phone,
                City = r.City,
                Governorate = r.Governorate,
                RankName = r.ApprovalItem?.Rank?.RankName,
                RankId = r.ApprovalItem?.RankID,
                CategoryId = r.ApprovalItem?.CategoryID,
                Gender = r.Gender,
                UnitName = r.ApprovalItem?.UnitName,
                SocialStatusName = r.SocialStatus?.StatusName,
                HealthStatusName = r.HealthStatus?.HealthStatusName,
                IsAlive = r.IsAlive,
                FileCount = visibleFiles.Count,
                FileID = visibleFiles.OrderByDescending(f => f.CreatedAt).Select(f => (int?)f.FileID).FirstOrDefault()
            };
        }).ToList();

        return ApiResponse<PagedResult<RetireeListDto>>.Success(new PagedResult<RetireeListDto>
        {
            Items = items, TotalCount = total, Page = page, PageSize = pageSize
        });
    }

    public async Task<ApiResponse<RetireeDto>> GetByNationalIDAsync(string nationalId)
    {
        var queries = await _access.ForCurrentOperationAsync();
        var retiree = await _unitOfWork.Retirees.Query()
            .IgnoreQueryFilters()
            .Include(r => r.SocialStatus)
            .Include(r => r.HealthStatus)
            .Include(r => r.ApprovalItem)
                .ThenInclude(a => a.Category)
            .Include(r => r.ApprovalItem)
                .ThenInclude(a => a.Rank)
            .FirstOrDefaultAsync(r => r.NationalID == nationalId && !r.IsDeleted);

        if (retiree == null)
            return ApiResponse<RetireeDto>.Fail("المتقاعد غير موجود");

        return ApiResponse<RetireeDto>.Success(MapToDto(retiree));
    }

    public async Task<ApiResponse<RetireeDto>> GetByMilitaryNumberAsync(string militaryNumber)
    {
        var queries = await _access.ForCurrentOperationAsync();
        var retiree = await _unitOfWork.Retirees.Query()
            .IgnoreQueryFilters()
            .Include(r => r.SocialStatus)
            .Include(r => r.HealthStatus)
            .Include(r => r.ApprovalItem)
                .ThenInclude(a => a.Category)
            .Include(r => r.ApprovalItem)
                .ThenInclude(a => a.Rank)
            .FirstOrDefaultAsync(r => r.MilitaryNumber == militaryNumber && !r.IsDeleted);

        if (retiree == null)
            return ApiResponse<RetireeDto>.Fail("المتقاعد غير موجود");

        return ApiResponse<RetireeDto>.Success(MapToDto(retiree));
    }



    public Task<ApiResponse<bool>> StageProfileUpdateAsync(int id, UpdateRetireeDto dto, int? userId = null) =>
        StageProfileCoreAsync(id, dto, userId);

    public Task<ApiResponse<bool>> StageFileOpeningAsync(int id, UpdateRetireeDto dto, bool isAlive, DateOnly? deathDate, int userId)
    {
        if (!_unitOfWork.HasActiveTransaction)
            throw new InvalidOperationException("تجهيز بيانات المتقاعد لفتح الملف يتطلب معاملة نشطة");
        return StageProfileCoreAsync(id, dto, userId, isAlive, deathDate);
    }

    private async Task<ApiResponse<bool>> StageProfileCoreAsync(int id, UpdateRetireeDto dto, int? userId,
        bool? initialIsAlive = null, DateOnly? deathDate = null)
    {
        var queries = initialIsAlive.HasValue
            ? await _access.ForPermissionAsync("File.Create")
            : await _access.ForCurrentOperationAsync();
        if (!await queries.CanEditRetireeAsync(id)) throw new PensionMS.Core.Exceptions.BranchScopeAccessException();
        var retiree = await _unitOfWork.Retirees.GetByIdAsync(id);
        if (retiree == null || retiree.IsDeleted)
            return ApiResponse<bool>.Fail("المتقاعد غير موجود");

        // حالة الحياة الأولية لا يجوز إعادة ضبطها باستعمال فتح ملف جديد أو بعد حذف ملف قديم.
        if (initialIsAlive.HasValue)
        {
            var duplicate = RetirementFileOpeningRules.EvaluatePreviousFile(await _unitOfWork.RetirementFiles.Query()
                .IgnoreQueryFilters().AnyAsync(f => f.RetireeID == id));
            if (!duplicate.IsAllowed) return ApiResponse<bool>.Fail(duplicate.Message!);
        }

        var healthStatusId = dto.HealthStatusID ?? (initialIsAlive.HasValue ? retiree.HealthStatusID : null);
        if (healthStatusId.HasValue &&
            (healthStatusId == HealthStatusConstants.Deceased || healthStatusId == HealthStatusConstants.Martyr) !=
            !(initialIsAlive ?? retiree.IsAlive))
            return ApiResponse<bool>.Fail("تغيير حالة حياة المتقاعد يتطلب الإجراء المخصص من صفحة الملف");

        if (dto.MilitaryNumber != null)
        {
            var number = PensionMS.Core.Helpers.StringHelpers.NormalizeDigits(dto.MilitaryNumber);
            if (string.IsNullOrWhiteSpace(number)) return ApiResponse<bool>.Fail("الرقم العسكري مطلوب");
            var previousNumber = PensionMS.Core.Helpers.StringHelpers.NormalizeDigits(retiree.MilitaryNumber);
            foreach (var key in new[] { number, previousNumber }
                .Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!).Distinct().OrderBy(n => n, StringComparer.Ordinal))
                await _unitOfWork.LockMilitaryNumberAsync(key);
            await _unitOfWork.LockRetireeEntitlementsAsync(id);
            await _unitOfWork.Retirees.ReloadAsync(retiree);
            if (PensionMS.Core.Helpers.StringHelpers.NormalizeDigits(retiree.MilitaryNumber) != previousNumber)
                return ApiResponse<bool>.Fail("تغير الرقم العسكري بالتزامن؛ أعد الطلب");
            if (!await queries.CanEditRetireeAsync(id)) throw new PensionMS.Core.Exceptions.BranchScopeAccessException();
            var match = await queries.FindEditableRetireeByMilitaryNumberAsync(number);
            if (!match.IsSuccess) return ApiResponse<bool>.Fail(match.Message!);
            if (match.Data != null && match.Data.RetireeID != id)
                return ApiResponse<bool>.Fail("الرقم العسكري مرتبط بمتقاعد آخر");
            retiree.MilitaryNumber = number;
        }
        string? photoPath = null;
        if (dto.PersonalPhoto != null)
        {
            var error = ValidatePhoto(dto.PersonalPhoto);
            if (error != null) return ApiResponse<bool>.Fail(error);
            try
            {
                using var stream = dto.PersonalPhoto.OpenReadStream();
                photoPath = await _fileStorage.SaveFileAsync(stream, dto.PersonalPhoto.FileName, "photos",
                    new[] { ".jpg", ".jpeg", ".png" }, 2L * 1024 * 1024);
                if (initialIsAlive.HasValue)
                {
                    var stagedPhotoPath = photoPath;
                    _unitOfWork.OnRollback(() => _fileStorage.DeleteFileAsync(stagedPhotoPath));
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "تعذر حفظ صورة المتقاعد {RetireeId}", id);
                return ApiResponse<bool>.Fail("تعذر حفظ الصورة الشخصية؛ لم يتم تعديل بيانات المتقاعد");
            }
        }

        if (!string.IsNullOrWhiteSpace(dto.FullName)) retiree.FullName = dto.FullName;
        if (!string.IsNullOrWhiteSpace(dto.NationalID)) retiree.NationalID = dto.NationalID;
        if (dto.LinkNumber != null) retiree.LinkNumber = dto.LinkNumber;
        if (dto.Gender.HasValue) retiree.Gender = dto.Gender.Value;
        if (dto.BirthDate.HasValue) retiree.BirthDate = dto.BirthDate;
        if (dto.Phone != null) retiree.Phone = dto.Phone;
        if (dto.Address != null) retiree.Address = dto.Address;
        if (dto.City != null) retiree.City = dto.City;
        if (dto.Governorate != null) retiree.Governorate = dto.Governorate;
        if (dto.SocialStatusID.HasValue) retiree.SocialStatusID = dto.SocialStatusID;
        if (dto.HealthStatusID.HasValue) retiree.HealthStatusID = dto.HealthStatusID;

        // الصورة السابقة تبقى متاحة لنسخة البيانات المعتمدة وسجل المراجعة.
        if (photoPath != null) retiree.PersonalPhotoPath = photoPath;

        if (initialIsAlive.HasValue)
        {
            retiree.IsAlive = initialIsAlive.Value;
            retiree.DeathDate = initialIsAlive.Value ? null : deathDate;
        }
        retiree.UpdatedAt = SystemTime.UtcNow;
        if (userId.HasValue) retiree.UpdatedByUserID = userId;
        return ApiResponse<bool>.Success(true);
    }

    public Task<ApiResponse<RetireeDto>> UpdateAsync(int id, UpdateRetireeDto dto, int userId) =>
        PensionMS.Infrastructure.Data.UnitOfWorkTransaction.ExecuteAsync(_unitOfWork, () => UpdateCoreAsync(id, dto, userId));

    private async Task<ApiResponse<RetireeDto>> UpdateCoreAsync(int id, UpdateRetireeDto dto, int userId)
    {
        var staged = await StageProfileUpdateAsync(id, dto, userId);
        if (!staged.IsSuccess) return ApiResponse<RetireeDto>.Fail(staged.Message!);
        var retiree = (await _unitOfWork.Retirees.GetByIdAsync(id))!;
        await _unitOfWork.SaveChangesAsync();
        var attachmentErrors = new List<string>();

        // تحديث الهوية الوطنية (دمج تلقائي)
        if (dto.IdDocument != null || dto.IdDocumentBack != null)
        {
            try
            {
                var uploadDto = new UploadDocumentDto
                {
                    DocumentTypeID = DocumentTypeConstants.NationalId,
                    RetireeID = retiree.RetireeID,
                    Notes = $"تحديث الهوية الوطنية للمتقاعد: {retiree.FullName}",
                    File = dto.IdDocument!,
                    FileBack = dto.IdDocumentBack
                };

                if (dto.IdDocument == null && dto.IdDocumentBack != null)
                {
                    uploadDto.File = dto.IdDocumentBack;
                    uploadDto.FileBack = null;
                }

                var uploaded = await _documentService.UploadAsync(uploadDto, userId);
                if (!uploaded.IsSuccess)
                    attachmentErrors.Add($"الهوية الوطنية: {uploaded.Message}");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "فشل في تحديث هوية المتقاعد {RetireeID}", retiree.RetireeID);
                attachmentErrors.Add("الهوية الوطنية: تعذر الرفع بشكل غير متوقع");
            }
        }

        await RefreshProfileAsync(id);
        var response = ApiResponse<RetireeDto>.Success(MapToDto(retiree), attachmentErrors.Count == 0
            ? "تم تحديث بيانات المتقاعد" : "تم تحديث بيانات المتقاعد مع تعذر رفع الهوية الوطنية");
        if (attachmentErrors.Count > 0) response.Errors = attachmentErrors;
        return response;
    }

    public async Task RefreshProfileAsync(int id)
    {
        var queries = await _access.ForCurrentOperationAsync();
        if (!await queries.CanEditRetireeAsync(id)) throw new PensionMS.Core.Exceptions.BranchScopeAccessException();
        _cache.Remove(RetireeCachePrefix + id);
        var fileIds = await queries.Query(_unitOfWork.RetirementFiles)
            .Where(f => f.RetireeID == id && !f.IsDeleted)
            .Select(f => f.FileID)
            .ToListAsync();

        foreach (var fileId in fileIds)
        {
            _cache.Remove(FileCachePrefix + fileId);
            await _missingDocumentService.RefreshComplianceCacheAsync(fileId);
        }
    }

    public async Task<ApiResponse<bool>> DeleteAsync(int id, int deletedByUserId)
    {
        var queries = await _access.ForCurrentOperationAsync();
        if (!await queries.CanEditRetireeAsync(id)) throw new PensionMS.Core.Exceptions.BranchScopeAccessException();
        await _unitOfWork.BeginTransactionAsync();
        try
        {
            var retiree = await _unitOfWork.Retirees.GetByIdAsync(id);
            if (retiree == null)
            {
                await _unitOfWork.RollbackAsync();
                return ApiResponse<bool>.Fail("المتقاعد غير موجود");
            }

            retiree.IsDeleted = true;
            retiree.DeletedAt = SystemTime.UtcNow;
            retiree.DeletedByUserID = deletedByUserId;

            _unitOfWork.Retirees.Update(retiree);
            await _unitOfWork.SaveChangesAsync();
            await _unitOfWork.CommitAsync();

            return ApiResponse<bool>.Success(true, "تم حذف المتقاعد");
        }
        catch
        {
            await _unitOfWork.RollbackAsync();
            throw;
        }
    }

    /// <summary>
    /// المباينة الشاملة — جمع كل بيانات المتقاعد
    /// </summary>
    public async Task<ApiResponse<RetireeStatementDto>> GetStatementAsync(int id)
    {
        var queries = await _access.ForCurrentOperationAsync();
        var retiree = await _unitOfWork.Retirees.Query()
            .IgnoreQueryFilters()
            .Include(r => r.SocialStatus)
            .Include(r => r.HealthStatus)
            .Include(r => r.ApprovalItem)
                .ThenInclude(a => a.Category)
            .Include(r => r.ApprovalItem)
                .ThenInclude(a => a.Rank)
            .FirstOrDefaultAsync(r => r.RetireeID == id && !r.IsDeleted);

        if (retiree == null)
            return ApiResponse<RetireeStatementDto>.Fail("المتقاعد غير موجود");

        // الموافقة الوزارية (1:1 مع المتقاعد)
        var approvalItems = new List<ApprovalItemSummaryDto>();
        if (retiree.ApprovalItem != null && (queries.Scope.AllBranches || await queries.Files().AnyAsync(f => f.RetireeID == id)))
        {
            approvalItems.Add(new ApprovalItemSummaryDto
            {
                ApprovalItemID = retiree.ApprovalItem.ApprovalItemID,
                BatchNumber = retiree.ApprovalItem.Batch?.BatchNumber ?? "غير محدد",
                MilitaryNumber = retiree.ApprovalItem.MilitaryNumber,
                FullName = retiree.ApprovalItem.FullName,
                Gender = retiree.ApprovalItem.Gender,
                RankName = retiree.ApprovalItem.Rank?.RankName,
                UnitName = retiree.ApprovalItem.UnitName,
                RetirementDate = retiree.ApprovalItem.RetirementDate,
                Salary = retiree.ApprovalItem.Salary,
                CategoryName = retiree.ApprovalItem.Category?.CategoryName,
                Notes = retiree.ApprovalItem.Notes,
                IsProcessed = retiree.ApprovalItem.IsProcessed
            });
        }

        // ملفات التقاعد (مع الرتبة لعرضها في الاستحقاقات لاحقاً)
        var files = await queries.Query(_unitOfWork.RetirementFiles)
            .AsNoTracking()
            .Include(f => f.Status)
            .Include(f => f.PensionBranch)
            .Where(f => f.RetireeID == id)
            .OrderByDescending(f => f.FileOpenDate)
            .Select(f => new RetirementFileSummaryDto
            {
                FileID = f.FileID,
                FileNumber = f.FileNumber,
                StatusName = f.Status != null ? f.Status.StatusName : null,
                RankName = FinancialEntitlementQueries.SelectForMonth(
                    queries.Query(_unitOfWork.FinancialEntitlements, null).AsNoTracking(), YemenTime.Today)
                    .Where(e => e.RetireeID == f.RetireeID)
                    .Select(e => e.Rank != null ? e.Rank.RankName : null).FirstOrDefault(),
                BranchName = f.PensionBranch != null ? f.PensionBranch.BranchName : "غير محدد",
                FileOpenDate = f.FileOpenDate
            })
            .ToListAsync();

        // التسويات
        var settlements = await queries.Query(_unitOfWork.SettlementItems)
            .AsNoTracking()
            .Include(s => s.Batch)
            .Include(s => s.Decision)
            .Include(s => s.CurrentRank)
            .Include(s => s.ProcessedRank)
            .Where(s => !s.IsDeleted && s.RetireeID == id)
            .OrderByDescending(s => s.CreatedAt)
            .Select(s => new SettlementSummaryDto
            {
                SettlementItemID = s.SettlementItemID,
                BatchNumber = s.Batch != null ? s.Batch.BatchNumber : "غير محدد",
                DecisionNumber = s.Decision != null ? s.Decision.DecisionNumber : null,
                DecisionDate = s.Decision != null ? s.Decision.DecisionDate : null,
                DecisionType = s.Decision != null ? s.Decision.DecisionType : null,
                CurrentRankName = s.CurrentRank != null ? s.CurrentRank.RankName : "غير محدد",
                ProcessedRankName = s.ProcessedRank != null ? s.ProcessedRank.RankName : "غير محدد",
                Notes = s.Notes,
                CreatedAt = s.CreatedAt
            })
            .ToListAsync();

        // رتبة كل استحقاق من مرجعه المحفوظ، لا من رتبة الملف الحالية.
        var onDate = YemenTime.Today;
        var entitlementQuery = queries.Query(_unitOfWork.FinancialEntitlements, null)
            .AsNoTracking().Where(e => e.RetireeID == id && !e.IsDeleted);
        var activeEntitlements = FinancialEntitlementQueries.SelectForMonth(entitlementQuery, onDate);
        var entitlements = await entitlementQuery
            .OrderByDescending(e => e.EffectiveDate)
            .ThenByDescending(e => e.EntitlementID)
            .Select(e => new EntitlementSummaryDto
            {
                EntitlementID = e.EntitlementID,
                IsActive = activeEntitlements.Any(active => active.EntitlementID == e.EntitlementID),
                RankName = e.Rank != null ? e.Rank.RankName : null,
                Amount = e.Amount,
                EffectiveDate = e.EffectiveDate,
                EndDate = e.EndDate
            })
            .ToListAsync();

        foreach (var entitlement in entitlements)
            entitlement.Status = PensionEntitlementRules.EvaluateReadState(entitlement.EffectiveDate,
                entitlement.EndDate, entitlement.IsActive, onDate).Status;

        var statement = new RetireeStatementDto
        {
            Retiree = MapToDto(retiree),
            ApprovalItems = approvalItems,
            RetirementFiles = files,
            Settlements = settlements,
            Entitlements = entitlements
        };

        return ApiResponse<RetireeStatementDto>.Success(statement);
    }



    public async Task<ApiResponse<RetireeFullDataDto>> GetFullDataAsync(int id)
    {
        var queries = await _access.ForCurrentOperationAsync();
        var retiree = await _unitOfWork.Retirees.Query()
            .AsNoTracking()
            .Include(r => r.ApprovalItem)
                .ThenInclude(a => a.Rank)
            .FirstOrDefaultAsync(r => r.RetireeID == id);

        if (retiree == null)
            return ApiResponse<RetireeFullDataDto>.Fail("المتقاعد غير موجود");

        var dto = new RetireeFullDataDto
        {
            RetireeID = retiree.RetireeID,
            FullName = retiree.FullName,
            NationalID = retiree.NationalID,
            MilitaryNumber = retiree.MilitaryNumber,
            RankName = retiree.ApprovalItem?.Rank?.RankName,
            LinkNumber = retiree.LinkNumber,
            Gender = retiree.Gender,
            BirthDate = retiree.BirthDate,
            Phone = retiree.Phone,
            Address = retiree.Address,
            City = retiree.City,
            Governorate = retiree.Governorate,
            SocialStatusID = retiree.SocialStatusID,
            HealthStatusID = retiree.HealthStatusID,
            IsAlive = retiree.IsAlive,
            DeathDate = retiree.DeathDate,
            PersonalPhotoPath = retiree.PersonalPhotoPath
        };

        return ApiResponse<RetireeFullDataDto>.Success(dto);
    }

    private static string? ValidatePhoto(IRemoteFile photo)
    {
        if (photo == null || photo.Length == 0)
            return "لم يتم تحديد صورة";

        var allowedExtensions = new[] { ".jpg", ".jpeg", ".png" };
        var extension = Path.GetExtension(photo.FileName).ToLowerInvariant();

        if (!allowedExtensions.Contains(extension))
            return "امتداد الصورة غير مسموح. المسموح: jpg, jpeg, png";

        if (photo.Length > 2 * 1024 * 1024) // 2 MB max
            return "حجم الصورة يجب ألا يتجاوز 2 ميجابايت";
        return null;
    }

    public Task<ApiResponse<string>> UploadPhotoAsync(int id, IRemoteFile photo) =>
        PensionMS.Infrastructure.Data.UnitOfWorkTransaction.ExecuteAsync(_unitOfWork, () => UploadPhotoCoreAsync(id, photo));

    private async Task<ApiResponse<string>> UploadPhotoCoreAsync(int id, IRemoteFile photo)
    {
        if (photo == null) return ApiResponse<string>.Fail("لم يتم تحديد صورة");
        var staged = await StageProfileUpdateAsync(id, new UpdateRetireeDto { PersonalPhoto = photo });
        if (!staged.IsSuccess) return ApiResponse<string>.Fail(staged.Message!);

        try
        {
            var retiree = (await _unitOfWork.Retirees.GetByIdAsync(id))!;
            await _unitOfWork.SaveChangesAsync();
            await RefreshProfileAsync(id);

            return ApiResponse<string>.Success(retiree.PersonalPhotoPath!, "تم رفع وتحديث صورة المتقاعد المخصصة بنجاح");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error uploading retiree photo for retiree {Id}", id);
            return ApiResponse<string>.Fail("حدث خطأ أثناء رفع الصورة. يرجى المحاولة لاحقاً");
        }
    }

    private static RetireeDto MapToDto(Retiree r) => new()
    {
        RetireeID = r.RetireeID,
        NationalID = r.NationalID,
        FullName = r.FullName,
        MilitaryNumber = r.MilitaryNumber,
        LinkNumber = r.LinkNumber,
        Gender = r.Gender,
        Phone = r.Phone,
        Address = r.Address,
        City = r.City,
        Governorate = r.Governorate,
        UnitName = r.ApprovalItem?.UnitName,
        RankName = r.ApprovalItem?.Rank?.RankName,
        CategoryName = r.ApprovalItem?.Category?.CategoryName,
        EnrollmentDate = r.ApprovalItem?.EnrollmentDate,
        RetirementDate = r.ApprovalItem?.RetirementDate,
        IsAlive = r.IsAlive,
        DeathDate = r.DeathDate,
        PersonalPhotoPath = r.PersonalPhotoPath,
        SocialStatusName = r.SocialStatus?.StatusName,
        HealthStatusName = r.HealthStatus?.HealthStatusName,
        CreatedAt = r.CreatedAt,
        PendingReviewStatus = (int)r.PendingReviewStatus
    };
}
