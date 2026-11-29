using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PensionMS.Core.Constants;
using PensionMS.Core.DTOs.Common;
using PensionMS.Core.DTOs.RetirementFiles;
using PensionMS.Core.Entities;
using PensionMS.Core.Interfaces;
using PensionMS.Core.Time;
using PensionMS.Core.Entities.Pension.Entitlements;
using PensionMS.Core.Entities.Pension.Files;
using PensionMS.Core.Entities.Audit;
using PensionMS.Core.Entities.Documents;
using PensionMS.Core.Entities.Payments;
using PensionMS.Core.Entities.Pension.Beneficiaries;

namespace PensionMS.Infrastructure.Services.Pension.RetirementFile;

public class FileReviewService : IFileReviewService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IAccessiblePensionRepository _access;
    private readonly IMissingDocumentService _missingDocuments;
    private readonly ILogger<FileReviewService>? _logger;

    public FileReviewService(IUnitOfWork unitOfWork, IAccessiblePensionRepository access, IMissingDocumentService missingDocuments,
        ILogger<FileReviewService>? logger = null)
    {
        _unitOfWork = unitOfWork;
        _access = access;
        _missingDocuments = missingDocuments;
        _logger = logger;
    }

    public async Task<ApiResponse<List<RetirementFileReviewDto>>> GetPendingReviewsAsync()
    {
        var files = await (await _access.ForPermissionAsync("File.Review.View")).Files()
            .AsNoTracking()
            .Where(f => !f.IsDeleted &&
                (f.ReviewStatus == FileReviewStatus.PendingReview ||
                 f.ReviewStatus == FileReviewStatus.Approved ||
                 f.ReviewStatus == FileReviewStatus.Rejected))
            .Select(f => new RetirementFileReviewDto
            {
                FileID = f.FileID,
                FileNumber = f.FileNumber,
                RetireeFullName = f.Retiree.FullName,
                NationalID = f.Retiree.NationalID,
                StatusID = f.StatusID,
                FileStatusName = f.Status!.StatusName,
                FileOpenDate = f.FileOpenDate,
                DocumentsCount = f.Documents.Count(d => !d.IsDeleted),
                MissingDocumentsCount = f.MissingDocuments.Count(m => m.Status == MissingDocumentStatusConstants.Pending),
                MissingDataCount = f.MissingDocumentsCount,
                HasRetireeInfo = f.Retiree != null,
                HasAllRequiredData = f.MissingDocumentsCount == 0,
                ReviewStatus = (int)f.ReviewStatus,
                ReviewRequestedAt = f.ReviewRequestedAt
            })
            .OrderByDescending(f => f.ReviewRequestedAt)
            .ToListAsync();

        return ApiResponse<List<RetirementFileReviewDto>>.Success(files);
    }

    public async Task<ApiResponse<FileReviewDiffDto>> GetReviewDiffAsync(int fileId)
    {
        var file = await (await _access.ForPermissionAsync("File.Review.View")).Files()
            .Include(f => f.Retiree)
            .AsNoTracking()
            .FirstOrDefaultAsync(f => f.FileID == fileId && !f.IsDeleted);

        if (file == null)
            return ApiResponse<FileReviewDiffDto>.Fail(FileReviewLocalization.FileNotFound);

        if (file.ReviewStatus is not (FileReviewStatus.PendingReview or FileReviewStatus.Approved or FileReviewStatus.Rejected))
            return ApiResponse<FileReviewDiffDto>.Fail(FileReviewLocalization.FileDoesNotNeedReview);

        var items = await LoadCurrentReviewItemsAsync(_unitOfWork.FileReviewItems.Query().AsNoTracking(), file);

        var lookups = await LoadLookupsAsync(fileId);

        var sections = items
            .GroupBy(i => new
            {
                i.SectionName,
                i.SectionType,
                i.EntityType,
                i.EntityID,
                EntityKey = i.AuditLog?.EntityKey
            })
            .Select(g =>
            {
                var first = g.First();
                return new FileReviewSectionDto
                {
                    SectionName = g.Key.SectionName ?? "",
                    SectionType = g.Key.SectionType ?? "",
                    EntityType = g.Key.EntityType,
                    EntityID = g.Key.EntityID,
                    EntityKey = g.Key.EntityKey,
                    EntityDisplayName = ReviewItemDisplayName(first),
                    FieldChanges = g.Select(i =>
                    {
                        var dto = new FieldChangeDto
                        {
                            FieldName = i.FieldName,
                            OldValue = i.OldValue,
                            NewValue = i.NewValue,
                            ItemId = i.ItemID,
                            ItemStatus = i.Status,
                            FieldChangesJson = i.FieldChangesJson,
                            ModifiedByUserName = i.AuditLog?.User?.FullName
                        };

                        if (!string.IsNullOrWhiteSpace(i.FieldChangesJson))
                        {
                            try
                            {
                                var fieldDetails = JsonSerializer.Deserialize<List<FieldChangeDetailDto>>(i.FieldChangesJson,
                                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                                if (fieldDetails != null)
                                {
                                    foreach (var field in fieldDetails)
                                    {
                                        var rawFieldName = FileReviewLocalization.ReverseArabicFieldName(
                                            field.FieldName);
                                        field.OldValue = FileReviewLocalization.ResolveValueFromLookups(
                                            rawFieldName, field.OldValue, lookups);
                                        field.NewValue = FileReviewLocalization.ResolveValueFromLookups(
                                            rawFieldName, field.NewValue, lookups);
                                        field.FieldName = FileReviewLocalization.GetArabicFieldName(rawFieldName);
                                    }

                                    dto.FieldDetails = fieldDetails;
                                    dto.FieldChangesJson = JsonSerializer.Serialize(fieldDetails, new JsonSerializerOptions
                                    {
                                        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
                                    });
                                }
                            }
                            catch (JsonException ex)
                            {
                                // تفاصيل الحقول تالفة التخزين: نُظهر البند مع تنبيه بدل إخفاء الفشل.
                                dto.FieldChangesParseError = true;
                                _logger?.LogWarning(ex, FileReviewLocalization.ReviewItemParseWarning,
                                    i.ItemID, fileId);
                            }
                        }

                        return dto;
                    }).ToList()
                };
            })
            .ToList();

        var firstItemWithUser = items.FirstOrDefault(i => i.AuditLog?.User != null);
        string? requestedByUserName = firstItemWithUser?.AuditLog?.User?.FullName;

        var result = new FileReviewDiffDto
        {
            FileID = file.FileID,
            FileNumber = file.FileNumber,
            RetireeFullName = file.Retiree?.FullName ?? "",
            ReviewRequestedAt = file.ReviewRequestedAt ?? SystemTime.UtcNow,
            ReviewRequestedByUserName = requestedByUserName,
            Sections = sections
        };

        return ApiResponse<FileReviewDiffDto>.Success(result);
    }

    private async Task<ApiResponse<bool>> WithReviewTransactionAsync(int fileId, Func<Task<ApiResponse<bool>>> action, string? permission = null)
    {
        var queries = permission is null ? null : await _access.ForPermissionAsync(permission);

        // Establish operation scope before acquiring a database lock. The post-lock
        // check below closes the race where file ownership changes while waiting.
        if (queries is not null && !await queries.Files().AnyAsync(f => f.FileID == fileId))
            return ApiResponse<bool>.Fail(FileReviewLocalization.FileNotFoundOrOutOfScope);

        var ownsTransaction = !_unitOfWork.HasActiveTransaction;
        if (ownsTransaction) await _unitOfWork.BeginTransactionAsync();
        try
        {
            await _unitOfWork.LockFileReviewAsync(fileId);
            if (queries is not null && !await queries.Files().AnyAsync(f => f.FileID == fileId))
            {
                if (ownsTransaction) await _unitOfWork.RollbackAsync();
                return ApiResponse<bool>.Fail(FileReviewLocalization.FileNotFoundOrOutOfScope);
            }
            var result = await action();
            if (ownsTransaction)
            {
                if (result.IsSuccess) await _unitOfWork.CommitAsync();
                else await _unitOfWork.RollbackAsync();
            }
            return result;
        }
        catch
        {
            if (ownsTransaction) await _unitOfWork.RollbackAsync();
            throw;
        }
    }

    // Mutation callers are idempotent; initial preparation only leaves New on explicit submission.
    public Task<ApiResponse<bool>> RequestReviewAsync(int fileId, int userId, DateTime? requestedAt = null)
        => WithReviewTransactionAsync(fileId, () => RequestReviewCoreAsync(fileId, userId, false, false, requestedAt));

    public Task<ApiResponse<bool>> SubmitReviewAsync(int fileId, int userId)
        => WithReviewTransactionAsync(fileId, () => RequestReviewCoreAsync(fileId, userId, true, false, null), "File.Edit.BasicData");

    public Task<ApiResponse<bool>> ReinstateEntitlementAsync(int fileId, int userId)
        => WithReviewTransactionAsync(fileId, () => RequestReviewCoreAsync(fileId, userId, true, true, null), "File.Edit.BasicData");

    private async Task<ApiResponse<bool>> RequestReviewCoreAsync(
        int fileId, int userId, bool submit, bool reinstate, DateTime? requestedAt)
    {
        var file = await _unitOfWork.RetirementFiles.Query().Include(f => f.Retiree)
            .FirstOrDefaultAsync(f => f.FileID == fileId);
        if (file != null) await _unitOfWork.RetirementFiles.ReloadAsync(file);
        if (file == null || file.IsDeleted) return ApiResponse<bool>.Fail(FileReviewLocalization.FileNotFound);
        if (reinstate && file.StatusID != FileStatusConstants.EntitlementEnded &&
            !(file.StatusID == FileStatusConstants.Pending && file.PreviousStatusID == FileStatusConstants.EntitlementEnded))
            return ApiResponse<bool>.Fail(FileReviewLocalization.ReinstateOnlyEndedFile);
        if (!submit && file.StatusID == FileStatusConstants.New && file.ReviewStatus == FileReviewStatus.None)
            return ApiResponse<bool>.Success(true, FileReviewLocalization.NewFileReviewHint);
        if (!reinstate && file.StatusID == FileStatusConstants.Pending && file.ReviewStatus == FileReviewStatus.PendingReview &&
            (!submit || !(await LoadCurrentReviewItemsAsync(_unitOfWork.FileReviewItems.Query(), file))
                .Any(i => i.Status == FileReviewItemStatusConstants.Rejected)))
            return ApiResponse<bool>.Success(true, FileReviewLocalization.FileWaitingForReview);
        var now = SystemTime.UtcNow;
        BeginReview(file, file, ResolveCycleStart(requestedAt, file, now), automatic: false, reinstate: reinstate);
        var state = await ApprovedPensionSnapshot.CaptureAsync(_unitOfWork, fileId, file.RetireeID);
        await _unitOfWork.FileReviewItems.AddAsync(new FileReviewItem
        {
            RetirementFileID = fileId, EntityType = SystemTableConstants.RetirementFiles,
            EntityID = fileId, EntityDisplayName = file.FileNumber,
            SectionName = FileReviewLocalization.ReviewFileSection, SectionType = "File",
            FieldName = reinstate
                ? FileReviewLocalization.ReinstateAction
                : FileReviewLocalization.SubmitForReviewAction,
            NewValue = FileReviewLocalization.ReviewEntireFile,
            FieldChangesJson = JsonSerializer.Serialize(new[]
            {
                new { fieldName = FileReviewLocalization.FileNumberField, oldValue = (string?)null, newValue = file.FileNumber },
                new { fieldName = FileReviewLocalization.RetireeNameField, oldValue = (string?)null, newValue = file.Retiree.FullName },
                new
                {
                    fieldName = FileReviewLocalization.EntitledPersonsField,
                    oldValue = (string?)null,
                    newValue = state.EntitledPersons.Count.ToString()
                },
                new
                {
                    fieldName = FileReviewLocalization.SalaryRecipientsField,
                    oldValue = (string?)null,
                    newValue = state.Recipients.Count.ToString()
                },
                new
                {
                    fieldName = FileReviewLocalization.PaymentBooksField,
                    oldValue = (string?)null,
                    newValue = state.Books.Count.ToString()
                }
            }),
            AuditLog = new AuditLog { UserID = userId, TableID = SystemTableConstants.RetirementFiles,
                RecordID = fileId, Action = "RequestReview", EntityDisplayName = file.FileNumber, CreatedAt = now },
            CreatedAt = now
        });
        await EnsureReviewHoldAsync(_unitOfWork.PensionSuspensions.Query(),
            _unitOfWork.PensionSuspensions.AddAsync, fileId, userId, now);
        await _unitOfWork.SaveChangesAsync();
        return ApiResponse<bool>.Success(true, FileReviewLocalization.ReviewSubmittedAndSuspended);
    }

    public Task<ApiResponse<bool>> ApproveReviewAsync(int fileId, int userId, string? notes = null)
        => WithReviewTransactionAsync(fileId, () => ApproveReviewCoreAsync(fileId, userId, notes), "File.Review.Approve");

    private async Task<ApiResponse<bool>> ApproveReviewCoreAsync(int fileId, int userId, string? notes)
    {
        var file = await _unitOfWork.RetirementFiles.GetByIdAsync(fileId);
        if (file != null) await _unitOfWork.RetirementFiles.ReloadAsync(file);
        if (file == null || file.IsDeleted)
            return ApiResponse<bool>.Fail(FileReviewLocalization.FileNotFound);

        if (file.ReviewStatus != FileReviewStatus.PendingReview)
            return ApiResponse<bool>.Fail(FileReviewLocalization.FileDoesNotNeedReview);

        var now = SystemTime.UtcNow;
        var evaluationDate = YemenTime.LocalDate(new DateTimeOffset(now));
        var activationError = await RetirementFileActivationValidator.ValidateAsync(
            _unitOfWork, _missingDocuments, fileId, evaluationDate, requireActiveEntitlement: true);
        if (activationError != null) return ApiResponse<bool>.Fail(activationError);

        var currentItems = await LoadCurrentReviewItemsAsync(_unitOfWork.FileReviewItems.Query(), file);
        if (currentItems.Any(i => i.Status == FileReviewItemStatusConstants.Rejected))
            return ApiResponse<bool>.Fail(FileReviewLocalization.RejectedItemsNeedCorrection);
        var pendingItems = currentItems.Where(i => i.Status == FileReviewItemStatusConstants.Pending).ToList();

        file.ReviewNotes = notes;
        foreach (var item in pendingItems)
        {
            item.Status = FileReviewItemStatusConstants.Approved;
            item.ReviewedByUserID = userId;
            item.ReviewedAt = now;
            item.ReviewNotes = notes;
            _unitOfWork.FileReviewItems.Update(item);
        }

        await _unitOfWork.SaveChangesAsync();
        await AutoResolveFileReviewCoreAsync(fileId);

        return ApiResponse<bool>.Success(true, FileReviewLocalization.AllItemsApproved);
    }

    public Task<ApiResponse<bool>> RejectReviewAsync(int fileId, int userId, string reason)
        => WithReviewTransactionAsync(fileId, () => RejectReviewCoreAsync(fileId, userId, reason), "File.Review.Reject");

    private async Task<ApiResponse<bool>> RejectReviewCoreAsync(int fileId, int userId, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) return ApiResponse<bool>.Fail(FileReviewLocalization.ReviewRejectionReasonRequired);
        var file = await _unitOfWork.RetirementFiles.GetByIdAsync(fileId);
        if (file != null) await _unitOfWork.RetirementFiles.ReloadAsync(file);
        if (file == null || file.IsDeleted)
            return ApiResponse<bool>.Fail(FileReviewLocalization.FileNotFound);

        if (file.ReviewStatus != FileReviewStatus.PendingReview)
            return ApiResponse<bool>.Fail(FileReviewLocalization.FileDoesNotNeedReview);

        var pendingItems = (await LoadCurrentReviewItemsAsync(_unitOfWork.FileReviewItems.Query(), file))
            .Where(i => i.Status == FileReviewItemStatusConstants.Pending).ToList();

        var now = SystemTime.UtcNow;
        file.ReviewNotes = reason.Trim();
        foreach (var item in pendingItems)
        {
            item.Status = FileReviewItemStatusConstants.Rejected;
            item.ReviewedByUserID = userId;
            item.ReviewedAt = now;
            item.ReviewNotes = reason;
            _unitOfWork.FileReviewItems.Update(item);
        }

        await _unitOfWork.SaveChangesAsync();
        await AutoResolveFileReviewCoreAsync(fileId);

        return ApiResponse<bool>.Success(true, FileReviewLocalization.AllItemsRejected);
    }

    private async Task<ApiResponse<bool>> WithItemReviewTransactionAsync(long itemId, Func<Task<ApiResponse<bool>>> action, string permission)
    {
        var queries = await _access.ForPermissionAsync(permission);
        var fileId = await queries.Query(_unitOfWork.FileReviewItems).AsNoTracking()
            .Where(i => i.ItemID == itemId).Select(i => (int?)i.RetirementFileID).FirstOrDefaultAsync();
        return fileId.HasValue
            ? await WithReviewTransactionAsync(fileId.Value, action, permission)
            : ApiResponse<bool>.Fail(FileReviewLocalization.ReviewItemNotFound);
    }

    public Task<ApiResponse<bool>> ApproveItemAsync(long itemId, int userId, string? notes = null)
        => WithItemReviewTransactionAsync(itemId, () => ApproveItemCoreAsync(itemId, userId, notes), "File.Review.Approve");

    private async Task<ApiResponse<bool>> ApproveItemCoreAsync(long itemId, int userId, string? notes)
    {
        var item = await _unitOfWork.FileReviewItems.Query()
            .FirstOrDefaultAsync(i => i.ItemID == itemId);
        if (item == null)
            return ApiResponse<bool>.Fail(FileReviewLocalization.ReviewItemNotFound);

        await _unitOfWork.FileReviewItems.ReloadAsync(item);
        var file = await _unitOfWork.RetirementFiles.GetByIdAsync(item.RetirementFileID);
        if (file != null) await _unitOfWork.RetirementFiles.ReloadAsync(file);
        if (file == null || file.IsDeleted || file.ReviewStatus != FileReviewStatus.PendingReview)
            return ApiResponse<bool>.Fail(FileReviewLocalization.FileNotPendingReview);

        var currentItems = await LoadCurrentReviewItemsAsync(_unitOfWork.FileReviewItems.Query(), file);
        if (!currentItems.Any(i => i.ItemID == itemId))
            return ApiResponse<bool>.Fail(FileReviewLocalization.ReviewItemFromPreviousCycle);

        if (item.Status != FileReviewItemStatusConstants.Pending)
            return ApiResponse<bool>.Fail(FileReviewLocalization.ReviewItemAlreadyDecided);

        var now = SystemTime.UtcNow;
        var evaluationDate = YemenTime.LocalDate(new DateTimeOffset(now));
        var isFinalApproval = currentItems.Where(i => i.Status == FileReviewItemStatusConstants.Pending)
            .All(i => i.ItemID == itemId);
        var activationError = await RetirementFileActivationValidator.ValidateAsync(
            _unitOfWork, _missingDocuments, item.RetirementFileID, evaluationDate, isFinalApproval);
        if (activationError != null) return ApiResponse<bool>.Fail(activationError);

        item.Status = FileReviewItemStatusConstants.Approved;
        item.ReviewedByUserID = userId;
        item.ReviewedAt = now;
        item.ReviewNotes = notes;

        _unitOfWork.FileReviewItems.Update(item);
        await _unitOfWork.SaveChangesAsync();

        await AutoResolveFileReviewCoreAsync(item.RetirementFileID);

        return ApiResponse<bool>.Success(true, FileReviewLocalization.ChangeApproved);
    }

    public Task<ApiResponse<bool>> RejectItemAsync(long itemId, int userId, string reason)
        => WithItemReviewTransactionAsync(itemId, () => RejectItemCoreAsync(itemId, userId, reason), "File.Review.Reject");

    private async Task<ApiResponse<bool>> RejectItemCoreAsync(long itemId, int userId, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) return ApiResponse<bool>.Fail(FileReviewLocalization.ItemRejectionReasonRequired);
        var item = await _unitOfWork.FileReviewItems.Query()
            .FirstOrDefaultAsync(i => i.ItemID == itemId);
        if (item == null)
            return ApiResponse<bool>.Fail(FileReviewLocalization.ReviewItemNotFound);

        await _unitOfWork.FileReviewItems.ReloadAsync(item);
        var file = await _unitOfWork.RetirementFiles.GetByIdAsync(item.RetirementFileID);
        if (file != null) await _unitOfWork.RetirementFiles.ReloadAsync(file);
        if (file == null || file.IsDeleted || file.ReviewStatus != FileReviewStatus.PendingReview)
            return ApiResponse<bool>.Fail(FileReviewLocalization.FileNotPendingReview);

        if (!(await LoadCurrentReviewItemsAsync(_unitOfWork.FileReviewItems.Query(), file)).Any(i => i.ItemID == itemId))
            return ApiResponse<bool>.Fail(FileReviewLocalization.ReviewItemFromPreviousCycle);

        if (item.Status != FileReviewItemStatusConstants.Pending)
            return ApiResponse<bool>.Fail(FileReviewLocalization.ReviewItemAlreadyDecided);

        item.Status = FileReviewItemStatusConstants.Rejected;
        item.ReviewedByUserID = userId;
        item.ReviewedAt = SystemTime.UtcNow;
        item.ReviewNotes = reason;

        _unitOfWork.FileReviewItems.Update(item);
        await _unitOfWork.SaveChangesAsync();


        await AutoResolveFileReviewCoreAsync(item.RetirementFileID);

        return ApiResponse<bool>.Success(true, FileReviewLocalization.ChangeRejected);
    }

    public async Task AutoResolveFileReviewAsync(int fileId)
        => await WithReviewTransactionAsync(fileId, async () =>
        {
            var file = await _unitOfWork.RetirementFiles.GetByIdAsync(fileId);
            if (file != null) await _unitOfWork.RetirementFiles.ReloadAsync(file);
            await AutoResolveFileReviewCoreAsync(fileId);
            return ApiResponse<bool>.Success(true);
        });

    private async Task AutoResolveFileReviewCoreAsync(int fileId)
    {
        var file = await _unitOfWork.RetirementFiles.GetByIdAsync(fileId);
        if (file == null || file.IsDeleted)
            return;

        if (file.ReviewStatus != FileReviewStatus.PendingReview) return;
        var currentItems = await LoadCurrentReviewItemsAsync(_unitOfWork.FileReviewItems.Query(), file);
        if (currentItems.Count == 0 || currentItems.Any(i => i.Status == FileReviewItemStatusConstants.Pending)) return;
        var rejectedCount = currentItems.Count(i => i.Status == FileReviewItemStatusConstants.Rejected);

        var now = SystemTime.UtcNow;
        file.ReviewStatus = rejectedCount > 0 ? FileReviewStatus.Rejected : FileReviewStatus.Approved;
        file.ReviewCompletedAt = now;

        file.StatusID = rejectedCount > 0 ? FileStatusConstants.Pending
            : await RetirementFileActivationValidator.ApprovedStatusAsync(_unitOfWork, file,
                YemenTime.LocalDate(new DateTimeOffset(now)));
        if (rejectedCount == 0)
        {
            var reviewerId = currentItems.OrderByDescending(i => i.ReviewedAt).FirstOrDefault()?.ReviewedByUserID;
            var approvedState = await ApprovedPensionSnapshot.CaptureAsync(_unitOfWork, fileId, file.RetireeID);
            approvedState.MarkReviewed();
            approvedState.ApprovedAtUtc = now;
            file.LastReviewedFileState = approvedState.Serialize();
            file.PreviousStatusID = null;
            var reviewHolds = await _unitOfWork.PensionSuspensions.Query().Where(s => s.FileID == fileId && !s.IsDeleted &&
                s.Status == SuspensionStatusConstants.Active && s.SuspensionSource == RetirementReviewConstants.SuspensionSource).ToListAsync();
            foreach (var hold in reviewHolds)
            {
                hold.Status = SuspensionStatusConstants.Lifted;
                hold.EndDate = now;
                hold.EndReason = FileReviewLocalization.ReviewApprovalReason;
                hold.EndedByUserID = reviewerId;
            }
            await _unitOfWork.StatusTransitionLogs.AddAsync(new StatusTransitionLog
            {
                TableID = SystemTableConstants.RetirementFiles, RecordID = fileId,
                OldStatusID = FileStatusConstants.Pending, NewStatusID = file.StatusID!.Value,
                Reason = FileReviewLocalization.ReviewApprovalReason, ChangedByUserID = reviewerId ?? LookupConstants.SystemUserId,
                TransitionDate = now
            });
        }

        await _unitOfWork.SaveChangesAsync();

        var entityStatus = rejectedCount > 0 ? (int)PendingReviewStatus.Rejected : (int)PendingReviewStatus.Approved;
        await SetEntityReviewStatusForFileAsync(fileId, entityStatus);
    }

    // ═══════════════════════════════════════
    //  PENDING REVIEW STATUS
    // ═══════════════════════════════════════

    private static async Task<List<FileReviewItem>> LoadCurrentReviewItemsAsync(
        IQueryable<FileReviewItem> query, PensionMS.Core.Entities.Pension.Files.RetirementFile file)
    {
        var items = await query.Include(i => i.AuditLog).ThenInclude(a => a!.User)
            .Where(i => i.RetirementFileID == file.FileID && file.ReviewRequestedAt.HasValue &&
                i.CreatedAt >= file.ReviewRequestedAt.Value).ToListAsync();

        return items.GroupBy(GetReviewItemKey).Select(g => g.OrderByDescending(i => i.CreatedAt)
            .ThenByDescending(i => i.ItemID).First()).OrderBy(i => i.CreatedAt).ToList();
    }

    private static string GetReviewItemKey(FileReviewItem item) => item.EntityID.HasValue
        ? $"{item.SectionType}:{item.EntityType}:{item.EntityID}:{item.AuditLog?.EntityKey}"
        : $"item:{item.ItemID}";

    private async Task SetEntityReviewStatusForFileAsync(int fileId, int newStatus)
    {
        var entitledPersons = await _unitOfWork.EntitledPersons.Query()
            .Where(e => e.FileID == fileId)
            .ToListAsync();
        foreach (var e in entitledPersons) e.PendingReviewStatus = (PendingReviewStatus)newStatus;

        var agents = await _unitOfWork.Agents.Query()
            .Where(a => a.FileID == fileId)
            .ToListAsync();
        foreach (var a in agents) a.PendingReviewStatus = (PendingReviewStatus)newStatus;

        var guardians = await _unitOfWork.Guardians.Query()
            .Where(g => g.FileID == fileId)
            .ToListAsync();
        foreach (var g in guardians) g.PendingReviewStatus = (PendingReviewStatus)newStatus;

        var books = await _unitOfWork.PaymentBooks.Query()
            .Where(b => b.FileID == fileId)
            .ToListAsync();
        foreach (var b in books) b.PendingReviewStatus = newStatus;

        var recipients = await _unitOfWork.SalaryRecipients.Query()
            .Where(r => r.FileID == fileId)
            .ToListAsync();
        foreach (var r in recipients) r.PendingReviewStatus = (PendingReviewStatus)newStatus;

        // فحص الوثيقة قرار مستقل؛ اعتماد الملف أو رفضه لا يغيّر نتيجة فحص وثيقة سابقة.

        var file = await _unitOfWork.RetirementFiles.Query()
            .Include(f => f.Retiree)
            .FirstOrDefaultAsync(f => f.FileID == fileId);
        if (file?.Retiree != null)
            file.Retiree.PendingReviewStatus = (PendingReviewStatus)newStatus;

        await _unitOfWork.SaveChangesAsync();
    }

    // Compatibility endpoint: resubmit for review; never clear rejection or restore data implicitly.
    // Every entity-to-file lookup runs inside the permission scope; out-of-scope records
    // are indistinguishable from missing ones.
    public async Task<ApiResponse<bool>> AcknowledgeEntityRejectionAsync(string entityType, int entityId, int userId)
    {
        var queries = await _access.ForPermissionAsync("File.Edit.BasicData");
        var fileIds = entityType switch
        {
            "EntitledPerson" => await queries.Query(_unitOfWork.EntitledPersons).Where(e => e.EntitledID == entityId).Select(e => e.FileID).ToListAsync(),
            "Agent" => await queries.Query(_unitOfWork.Agents).Where(e => e.AgentID == entityId).Select(e => e.FileID).ToListAsync(),
            "Guardian" => await queries.Query(_unitOfWork.Guardians).Where(e => e.GuardianID == entityId).Select(e => e.FileID).ToListAsync(),
            "PaymentBook" => await queries.Query(_unitOfWork.PaymentBooks).Where(e => e.PaymentBookID == entityId).Select(e => e.FileID).ToListAsync(),
            "SalaryRecipient" => await queries.Query(_unitOfWork.SalaryRecipients).Where(e => e.RecipientID == entityId).Select(e => e.FileID).ToListAsync(),
            "Retiree" => await queries.Files().Where(f => f.RetireeID == entityId).Select(f => f.FileID).ToListAsync(),
            _ => new List<int>()
        };
        if (fileIds.Count == 0) return ApiResponse<bool>.Fail(FileReviewLocalization.ReviewRecordNotFoundOrUnsupported);
        return await Data.UnitOfWorkTransaction.ExecuteAsync(_unitOfWork, async () =>
        {
            foreach (var fileId in fileIds.Distinct().Order())
            {
                var result = await SubmitReviewAsync(fileId, userId);
                if (!result.IsSuccess) return result;
            }
            return ApiResponse<bool>.Success(true, FileReviewLocalization.ChangesSubmittedAndSuspended);
        });
    }

    // Persistence adapters use these review operations without constructing the application
    // service (which depends on the same DbContext). They never save or own a transaction.
    // The review cycle boundary only moves forward: a caller-supplied timestamp older than
    // the previous cycle (stale entity timestamps) or in the future must not shift the
    // cycle start, or diff queries would pull earlier-cycle items into this cycle.
    internal static DateTime ResolveCycleStart(DateTime? requestedAt, Core.Entities.Pension.Files.RetirementFile baseline, DateTime now)
    {
        if (!requestedAt.HasValue) return now;
        var floor = baseline.ReviewCompletedAt ?? baseline.ReviewRequestedAt;
        var valid = requestedAt.Value <= now && (floor == null || requestedAt.Value > floor.Value);
        return valid ? requestedAt.Value : now;
    }

    internal static bool BeginReview(Core.Entities.Pension.Files.RetirementFile file, Core.Entities.Pension.Files.RetirementFile baseline,
        DateTime now, bool automatic, bool reinstate = false)
    {
        if (automatic && baseline.StatusID == FileStatusConstants.New && baseline.ReviewStatus == FileReviewStatus.None)
            return false;
        var previousStatus = reinstate ? FileStatusConstants.Active
            : baseline.StatusID != FileStatusConstants.Pending ? baseline.StatusID : baseline.PreviousStatusID;
        var requestedAt = automatic && baseline.StatusID == FileStatusConstants.Pending &&
            baseline.ReviewStatus == FileReviewStatus.PendingReview && baseline.ReviewRequestedAt.HasValue
                ? baseline.ReviewRequestedAt : now;
        file.PreviousStatusID = previousStatus;
        file.StatusID = FileStatusConstants.Pending;
        file.ReviewStatus = FileReviewStatus.PendingReview;
        file.ReviewRequestedAt = requestedAt;
        file.ReviewNotes = null;
        return true;
    }

    internal static bool RequiresPreviousSnapshot(Core.Entities.Pension.Files.RetirementFile file) =>
        ApprovedPensionSnapshot.Read(file.LastReviewedFileState) == null &&
        (file.StatusID == FileStatusConstants.Active || file.ReviewStatus == FileReviewStatus.Approved);

    internal static void EnsureReviewHold(IQueryable<PensionSuspension> holds, Action<PensionSuspension> add,
        int fileId, int userId, DateTime now)
    {
        if (!ReviewHolds(holds, fileId).Any()) add(CreateReviewHold(fileId, userId, now));
    }

    internal static async Task EnsureReviewHoldAsync(IQueryable<PensionSuspension> holds,
        Func<PensionSuspension, Task> add, int fileId, int userId, DateTime now,
        CancellationToken cancellationToken = default)
    {
        if (!await ReviewHolds(holds, fileId).AnyAsync(cancellationToken))
            await add(CreateReviewHold(fileId, userId, now));
    }

    private static IQueryable<PensionSuspension> ReviewHolds(IQueryable<PensionSuspension> holds, int fileId) =>
        holds.Where(s => s.FileID == fileId && !s.IsDeleted &&
            s.SuspensionSource == RetirementReviewConstants.SuspensionSource && s.Status == SuspensionStatusConstants.Active);

    private static PensionSuspension CreateReviewHold(int fileId, int userId, DateTime now) => new()
    {
        FileID = fileId, SuspensionDate = now,
        SuspensionSource = RetirementReviewConstants.SuspensionSource,
        SuspensionReason = RetirementReviewConstants.SuspensionReason, Status = SuspensionStatusConstants.Active
    };

    internal sealed record ReviewDataChange(object Entity, int EntityID, int? SecondaryKey,
        string SectionType, string? OldJson, string NewJson, bool IsDeleted, int UserID);

    internal static FileReviewItem RecordDataChange(IQueryable<FileReviewItem> items,
        Core.Entities.Pension.Files.RetirementFile file, ReviewDataChange change, DateTime now) =>
        CreateDataChange(file.FileID, change, FirstChangeVersion(items, file, change).FirstOrDefault(), now);

    internal static async Task<FileReviewItem> RecordDataChangeAsync(IQueryable<FileReviewItem> items,
        Core.Entities.Pension.Files.RetirementFile file, ReviewDataChange change, DateTime now, CancellationToken cancellationToken) =>
        CreateDataChange(file.FileID, change,
            await FirstChangeVersion(items, file, change).FirstOrDefaultAsync(cancellationToken), now);

    private static IOrderedQueryable<FileReviewItem> FirstChangeVersion(IQueryable<FileReviewItem> items,
        Core.Entities.Pension.Files.RetirementFile file, ReviewDataChange change) => items.AsNoTracking().Include(i => i.AuditLog)
        .Where(i => i.RetirementFileID == file.FileID && i.CreatedAt >= file.ReviewRequestedAt &&
            i.SectionType == change.SectionType && i.EntityID == change.EntityID &&
            i.AuditLog != null && i.AuditLog.EntityKey == change.SecondaryKey)
        .OrderBy(i => i.CreatedAt).ThenBy(i => i.ItemID);

    private static FileReviewItem CreateDataChange(int fileId, ReviewDataChange change, FileReviewItem? firstVersion, DateTime now)
    {
        var originalJson = firstVersion?.AuditLog != null ? firstVersion.AuditLog.OldValues : change.OldJson;
        var section = FileReviewLocalization.ReviewSection(change.Entity);
        var entityDisplayName = ReviewEntityDisplayName(change.Entity) ?? $"{section} #{change.EntityID}";
        return new FileReviewItem
        {
            RetirementFileID = fileId, EntityType = ReviewEntityType(change.Entity), EntityID = change.EntityID,
            EntityDisplayName = entityDisplayName,
            AuditLog = new AuditLog
            {
                UserID = change.UserID, TableID = SystemTableConstants.RetirementFiles, RecordID = fileId,
                Action = "ReviewDataChange", EntityKey = change.SecondaryKey, EntityDisplayName = entityDisplayName,
                OldValues = originalJson, NewValues = change.NewJson, CreatedAt = now
            },
            FieldName = change.OldJson == null
                ? FileReviewLocalization.AddedAction
                : change.IsDeleted
                    ? FileReviewLocalization.DeletedAction
                    : FileReviewLocalization.UpdatedAction,
            OldValue = change.OldJson == null ? null : FileReviewLocalization.PreviousData,
            NewValue = FileReviewLocalization.ChangesAwaitingReview,
            SectionType = change.SectionType, SectionName = section,
            FieldChangesJson = CreateFieldChanges(originalJson, change.NewJson), CreatedAt = now
        };
    }

    private static string? ReviewEntityDisplayName(object entity) => entity switch
    {
        Retiree retiree => FirstNonEmpty(retiree.FullName),
        Core.Entities.Pension.Files.RetirementFile file => FirstNonEmpty(file.FileNumber),
        EntitledPerson person => FirstNonEmpty(person.FullName),
        Agent agent => FirstNonEmpty(agent.FullName),
        Guardian guardian => FirstNonEmpty(guardian.FullName),
        GuardianEntitledPerson relation => FirstNonEmpty(
            relation.Guardian?.FullName, relation.EntitledPerson?.FullName),
        SalaryRecipient recipient => FirstNonEmpty(
            recipient.Retiree?.FullName, recipient.Agent?.FullName,
            recipient.EntitledPerson?.FullName, recipient.Guardian?.FullName,
            recipient.RecipientType),
        PaymentBook book => FirstNonEmpty(book.BookNumber, book.RecipientName),
        FinancialEntitlement entitlement => FirstNonEmpty(
            entitlement.Retiree?.FullName, entitlement.Notes),
        Document document => FirstNonEmpty(document.FileName, document.DocumentNumber),
        DocumentPledge pledge => FirstNonEmpty(pledge.PledgedByName, pledge.PledgeNumber),
        DocumentExemption exemption => FirstNonEmpty(exemption.DirectiveSource, exemption.Notes),
        MissingDocument missing => FirstNonEmpty(
            missing.DocumentType?.TypeName, missing.Notes),
        FileNote note => FirstNonEmpty(note.NoteType, note.NoteText),
        _ => null
    };

    private static string? FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim();

    private static string ReviewItemDisplayName(FileReviewItem item)
    {
        var section = item.SectionName ?? string.Empty;
        var candidates = new[] { item.EntityDisplayName, item.AuditLog?.EntityDisplayName };
        var name = candidates.FirstOrDefault(value =>
            !string.IsNullOrWhiteSpace(value) && !string.Equals(value, section, StringComparison.Ordinal));

        return name?.Trim() ?? (item.EntityID.HasValue ? $"{section} #{item.EntityID}" : section);
    }

    private static string CreateFieldChanges(string? oldJson, string newJson)
    {
        var oldValues = oldJson == null ? new Dictionary<string, JsonElement>()
            : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(oldJson)!;
        var values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(newJson)!;
        return JsonSerializer.Serialize(values.Where(p => !oldValues.TryGetValue(p.Key, out var old) || old.ToString() != p.Value.ToString())
            .Select(p => new { fieldName = p.Key, oldValue = oldValues.TryGetValue(p.Key, out var old) ? old.ToString() : null, newValue = p.Value.ToString() }));
    }

    internal static int ReviewEntityType(object entity) => entity switch
    {
        Retiree => 1, Core.Entities.Pension.Files.RetirementFile => 2, EntitledPerson => 3, Agent => 4, Guardian => 5,
        Document => 6, FinancialEntitlement => 13, SalaryRecipient => 12,
        DocumentPledge => 7, MissingDocument => 8, DocumentExemption => 9, FileNote => 10,
        PaymentBook => SystemTableConstants.PaymentBooks,
        GuardianEntitledPerson => SystemTableConstants.GuardianEntitledPersons, _ => 0
    };

    private async Task<Dictionary<string, Dictionary<int, string>>> LoadLookupsAsync(int fileId)
    {
        var lookups = new Dictionary<string, Dictionary<int, string>>();

        var socialStatuses = await _unitOfWork.SocialStatuses.Query().AsNoTracking()
            .ToDictionaryAsync(s => s.SocialStatusID, s => s.StatusName);
        lookups["SocialStatusID"] = socialStatuses;

        var healthStatuses = await _unitOfWork.HealthStatuses.Query().AsNoTracking()
            .ToDictionaryAsync(s => s.HealthStatusID, s => s.HealthStatusName);
        lookups["HealthStatusID"] = healthStatuses;

        var fileStatuses = await _unitOfWork.FileStatuses.Query().AsNoTracking()
            .ToDictionaryAsync(s => s.StatusID, s => s.StatusName);
        lookups["StatusID"] = fileStatuses;

        var ranks = await _unitOfWork.Ranks.Query().AsNoTracking()
            .ToDictionaryAsync(r => r.RankID, r => r.RankName);
        lookups["RankID"] = ranks;

        var categories = await _unitOfWork.RetireeCategories.Query().AsNoTracking()
            .Where(c => c.IsActive)
            .ToDictionaryAsync(c => c.CategoryID, c => c.CategoryName);
        lookups["CategoryID"] = categories;

        var branches = await _unitOfWork.PensionFundBranches.Query().AsNoTracking()
            .Where(b => b.IsActive)
            .ToDictionaryAsync(b => b.PensionBranchID, b => b.BranchName);
        lookups["PensionBranchID"] = branches;
        lookups["BranchID"] = branches;

        var relationships = await _unitOfWork.Relationships.Query().AsNoTracking()
            .ToDictionaryAsync(r => r.RelationshipID, r => r.RelationshipName);
        lookups["RelationshipID"] = relationships;

        lookups["EntitledID"] = await _unitOfWork.EntitledPersons.Query().IgnoreQueryFilters().AsNoTracking().Where(e => e.FileID == fileId)
            .ToDictionaryAsync(e => e.EntitledID, e => e.FullName);

        return lookups;
    }
}
