using Microsoft.EntityFrameworkCore;
using PensionMS.Core.Constants;
using PensionMS.Core.Rules.Entitlements;
using PensionMS.Core.Rules.RetirementFiles;
using PensionMS.Core.DTOs.Common;
using PensionMS.Core.DTOs.Notifications;
using PensionMS.Core.DTOs.RetirementFiles;
using PensionMS.Core.Entities;
using PensionMS.Core.Interfaces;
using PensionMS.Core.DTOs.Financial;
using PensionMS.Core.Time;
using PensionMS.Infrastructure.Services.Pension.Entitlements;
using PensionMS.Core.Entities.Pension.Entitlements;
using PensionMS.Core.Entities.Pension.Files;

namespace PensionMS.Infrastructure.Services.Pension.RetirementFile;

/// <summary>
/// خدمة إدارة حالات ملفات التقاعد والتحولات المسموحة وتوثيقها.
/// تم فصل هذه الخدمة عن RetirementFileService لتحقيق مبدأ المسؤولية الأحادية (SRP).
/// </summary>
public class FileStatusService : IFileStatusService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IAccessiblePensionRepository _access;
    private readonly IFileReviewService _reviewService;
    private readonly IImmutableAuditService _auditService;
    private readonly INotificationService _notificationService;

    public FileStatusService(
        IUnitOfWork unitOfWork,
        IImmutableAuditService auditService,
        INotificationService notificationService, IFileReviewService reviewService, IAccessiblePensionRepository access)
    {
        _access = access;
        _unitOfWork = unitOfWork;
        _reviewService = reviewService;
        _auditService = auditService;
        _notificationService = notificationService;
    }

    public async Task<ApiResponse<bool>> ChangeStatusAsync(int id, int newStatusId, string? reason, int userId)
    {
        var queries = await _access.ForCurrentOperationAsync();
        if (newStatusId == FileStatusConstants.Pending)
            return await _reviewService.SubmitReviewAsync(id, userId);
        if (newStatusId != FileStatusConstants.EntitlementEnded)
            return ApiResponse<bool>.Fail("التفعيل يتم تلقائياً باعتماد المراجعة؛ الإيقاف يخص المعاش فقط");
        return await Data.UnitOfWorkTransaction.ExecuteAsync(_unitOfWork, async () =>
        {
            await _unitOfWork.LockFileReviewAsync(id);
            var file = await queries.Query(_unitOfWork.RetirementFiles).FirstOrDefaultAsync(e => e.FileID == id);
            if (file == null || file.IsDeleted) return ApiResponse<bool>.Fail("الملف غير موجود");
            await _unitOfWork.RetirementFiles.ReloadAsync(file);
            if (!RetirementFileStatusRules.CanTransition(file.StatusID ?? 0,
                    FileStatusConstants.EntitlementEnded, file.ReviewStatus))
                return ApiResponse<bool>.Fail("يجب اعتماد المراجعة قبل إنهاء استحقاق الملف");
            var now = SystemTime.UtcNow;
            var evaluationDate = YemenTime.LocalDate(new DateTimeOffset(now));
            var periods = queries.Query(_unitOfWork.FinancialEntitlements).AsNoTracking()
                .Where(e => e.RetireeID == file.RetireeID);
            var state = await EvaluateEntitlementStateAsync(periods, evaluationDate);
            if (!RetirementFileStatusRules.CanTransition(file.StatusID ?? 0,
                    FileStatusConstants.EntitlementEnded, file.ReviewStatus, state))
                return ApiResponse<bool>.Fail(state switch
                {
                    FinancialEntitlementSelectionState.Active => "لا يمكن إنهاء الملف ما دام الاستحقاق المالي ساريًا",
                    FinancialEntitlementSelectionState.Future => "لا يمكن إنهاء الملف لوجود استحقاق مالي مستقبلي",
                    FinancialEntitlementSelectionState.None => "لا يمكن إنهاء الملف لعدم وجود استحقاق مالي",
                    _ => throw new ArgumentOutOfRangeException()
                });
            file.StatusID = FileStatusConstants.EntitlementEnded;
            file.ClosedDate = now;
            file.StatusReason = reason;

            await _unitOfWork.StatusTransitionLogs.AddAsync(new StatusTransitionLog
            {
                TableID = SystemTableConstants.RetirementFiles, RecordID = id,
                OldStatusID = FileStatusConstants.Active, NewStatusID = FileStatusConstants.EntitlementEnded,
                ChangedByUserID = userId, Reason = reason, TransitionDate = now
            });
            await _unitOfWork.SaveChangesAsync();
            await _auditService.LogAsync(userId, "", "EntitlementEnded", "RetirementFile", id, "2", "4");
            return ApiResponse<bool>.Success(true, "انتهت جميع استحقاقات الملف مع الاحتفاظ ببياناته وسجله");
        });
    }

    public async Task<ApiResponse<List<FileStatusDto>>> GetAllowedStatusTransitionsAsync(int fileId)
    {
        var queries = await _access.ForCurrentOperationAsync();
        var file = await queries.Query(_unitOfWork.RetirementFiles).FirstOrDefaultAsync(e => e.FileID == fileId);
        if (file == null)
            return ApiResponse<List<FileStatusDto>>.Fail("الملف غير موجود");

        var currentStatusId = file.StatusID ?? 0;
        FinancialEntitlementSelectionState? financialState = null;
        if (currentStatusId == FileStatusConstants.Active && file.ReviewStatus == FileReviewStatus.Approved)
        {
            var now = SystemTime.UtcNow;
            var evaluationDate = YemenTime.LocalDate(new DateTimeOffset(now));
            var periods = queries.Query(_unitOfWork.FinancialEntitlements).AsNoTracking()
                .Where(e => e.RetireeID == file.RetireeID);
            financialState = await EvaluateEntitlementStateAsync(periods, evaluationDate);
        }
        var allowedTransitions = RetirementFileStatusRules.GetAllowedTransitions(currentStatusId,
            file.ReviewStatus, financialState);

        if (allowedTransitions.Count == 0)
            return ApiResponse<List<FileStatusDto>>.Success(new List<FileStatusDto>());

        var allStatuses = await _unitOfWork.FileStatuses.Query()
            .AsNoTracking()
            .ToListAsync();

        var statuses = allStatuses
            .Where(s => allowedTransitions.Contains(s.StatusID))
            .Select(s => new FileStatusDto
            {
                StatusID = s.StatusID,
                StatusName = FileStatusConstants.Name(s.StatusID),
                Color = s.StatusColor
            })
            .ToList();

        return ApiResponse<List<FileStatusDto>>.Success(statuses);
    }

    public async Task<ApiResponse<List<FileStatusDto>>> GetFileStatusesAsync()
    {
        var allowedIds = new[] { FileStatusConstants.New, FileStatusConstants.Active,
            FileStatusConstants.Pending, FileStatusConstants.EntitlementEnded };

        var allStatuses = await _unitOfWork.FileStatuses.Query()
            .AsNoTracking()
            .ToListAsync();

        var statuses = allStatuses
            .Where(s => allowedIds.Contains(s.StatusID))
            .Select(s => new FileStatusDto
            {
                StatusID = s.StatusID,
                StatusName = FileStatusConstants.Name(s.StatusID),
                Color = s.StatusColor
            })
            .ToList();

        return ApiResponse<List<FileStatusDto>>.Success(statuses);
    }

    // ═══════════════════════════════════════
    // PRIVATE HELPERS
    // ═══════════════════════════════════════

    private static async Task<FinancialEntitlementSelectionState> EvaluateEntitlementStateAsync(
        IQueryable<FinancialEntitlement> periods, DateOnly evaluationDate)
    {
        var selected = await FinancialEntitlementQueries.SelectForMonth(periods, evaluationDate).FirstOrDefaultAsync();
        var dates = await periods.Where(e => !e.IsDeleted).Select(e => e.EffectiveDate).ToListAsync();
        var monthEnd = FinancialEntitlementQueries.MonthOf(evaluationDate).Through.ToDateTime(TimeOnly.MinValue);
        return PensionEntitlementRules.EvaluateSelectionState(selected,
            dates.Any(e => e.Date > monthEnd), dates.Count > 0);
    }

}
