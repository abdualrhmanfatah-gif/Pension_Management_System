using Microsoft.EntityFrameworkCore;
using PensionMS.Core.Constants;
using PensionMS.Core.Rules.Entitlements;
using PensionMS.Core.DTOs.Common;
using PensionMS.Core.DTOs.Financial;
using PensionMS.Core.DTOs.Notifications;
using PensionMS.Core.Entities;
using PensionMS.Core.Interfaces;
using PensionMS.Core.Entities.Lookups;
using PensionMS.Core.Entities.Pension.Beneficiaries;
using PensionMS.Core.Entities.Pension.Entitlements;

namespace PensionMS.Infrastructure.Services.Pension.Entitlements;

public class FinancialEntitlementService : IFinancialEntitlementService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IAccessiblePensionRepository _access;
    private readonly INotificationService _notificationService;
    private readonly IImmutableAuditService _auditService;

    public FinancialEntitlementService(IUnitOfWork unitOfWork, INotificationService notificationService, IImmutableAuditService auditService, IAccessiblePensionRepository access)
    {
        _access = access;
        _unitOfWork = unitOfWork;
        _notificationService = notificationService;
        _auditService = auditService;
    }

    public async Task<ApiResponse<List<FinancialEntitlementDto>>> GetByRetireeIdAsync(int retireeId)
    {
        var queries = await _access.ForCurrentOperationAsync();
        var onDate = PensionMS.Core.Time.YemenTime.Today;
        var rows = await queries.Query(_unitOfWork.FinancialEntitlements).AsNoTracking()
            .Include(e => e.Retiree).Include(e => e.Rank).Where(e => e.RetireeID == retireeId && !e.IsDeleted)
            .OrderByDescending(e => e.EffectiveDate).ThenByDescending(e => e.EntitlementID).ToListAsync();
        return ApiResponse<List<FinancialEntitlementDto>>.Success(MapHistory(rows, onDate));
    }

    public async Task<ApiResponse<FinancialEntitlementSelectionDto>> GetActiveByRetireeIdAsync(int retireeId, DateOnly onDate)
    {
        var queries = await _access.ForCurrentOperationAsync();
        var rows = queries.Query(_unitOfWork.FinancialEntitlements)
            .Where(e => e.RetireeID == retireeId);
        var newest = await FinancialEntitlementQueries.SelectForMonth(rows, onDate)
            .AsNoTracking().Include(e => e.Retiree).Include(e => e.Rank)
            .FirstOrDefaultAsync();
        var dates = await rows.AsNoTracking().Where(e => !e.IsDeleted)
            .Select(e => e.EffectiveDate).ToListAsync();
        var monthEnd = FinancialEntitlementQueries.MonthOf(onDate).Through.ToDateTime(TimeOnly.MinValue);
        var state = PensionEntitlementRules.EvaluateSelectionState(newest,
            dates.Any(e => e.Date > monthEnd), dates.Count > 0);
        var dto = state == FinancialEntitlementSelectionState.Active && newest != null
            ? MapToDto(newest, true, onDate)
            : null;
        return ApiResponse<FinancialEntitlementSelectionDto>.Success(new(state, dto));
    }

    public async Task<ApiResponse<FinancialEntitlementDto>> GetByIdAsync(int id)
    {
        var queries = await _access.ForCurrentOperationAsync();
        var onDate = PensionMS.Core.Time.YemenTime.Today;
        var entitlement = await queries.Query(_unitOfWork.FinancialEntitlements)
            .AsNoTracking()
            .Include(e => e.Retiree)
            .Include(e => e.Rank)
            .FirstOrDefaultAsync(e => e.EntitlementID == id && !e.IsDeleted);

        if (entitlement == null)
            return ApiResponse<FinancialEntitlementDto>.Fail("الاستحقاق المالي غير موجود");

        var activeId = await FinancialEntitlementQueries.SelectForMonth(queries.Query(_unitOfWork.FinancialEntitlements), onDate)
            .Where(e => e.RetireeID == entitlement.RetireeID).Select(e => (int?)e.EntitlementID).FirstOrDefaultAsync();
        var dto = MapToDto(entitlement, activeId == entitlement.EntitlementID, onDate);
        return ApiResponse<FinancialEntitlementDto>.Success(dto);
    }

    public async Task<ApiResponse<SettlementEntitlementResult>> ApplySettlementAsync(int itemId, int retireeId, int userId, DateTime appliedAtUtc)
    {
        RequireTransaction();
        await _unitOfWork.LockRetireeEntitlementsAsync(retireeId);
        var queries = await _access.ForCurrentOperationAsync();
        if (!await queries.CanEditRetireeAsync(retireeId)) throw new PensionMS.Core.Exceptions.BranchScopeAccessException();
        var retiree = await queries.EditableRetirees().Include(r => r.ApprovalItem)
            .FirstOrDefaultAsync(r => r.RetireeID == retireeId && !r.IsDeleted);
        if (retiree == null) return ApiResponse<SettlementEntitlementResult>.Fail("المتقاعد غير موجود ضمن نطاق العملية");
        var source = await _unitOfWork.SettlementItems.Query().AsNoTracking()
            .FirstOrDefaultAsync(s => s.SettlementItemID == itemId && !s.IsDeleted);
        if (source == null || source.RetireeID.HasValue && source.RetireeID != retireeId ||
            !SettlementExecutionRules.MilitaryNumbersMatch(source.MilitaryNumber, retiree.MilitaryNumber))
            return ApiResponse<SettlementEntitlementResult>.Fail("بند التسوية لا يطابق المتقاعد");
        // Resolve a committed identity before loading current prices or validating a new application.
        if (source.ExecutedAt.HasValue)
        {
            var effect = source.FinancialEntitlementID.HasValue
                ? await _unitOfWork.FinancialEntitlements.Query().AsNoTracking().Include(e => e.Retiree).Include(e => e.Rank)
                    .FirstOrDefaultAsync(e => e.EntitlementID == source.FinancialEntitlementID &&
                        e.RetireeID == retireeId && !e.IsDeleted)
                : null;
            if (source.ExecutedByUserID == null || !HasMatchingSettlementEffect(retireeId,
                source.ProcessedRankID, source.ExecutedAt.Value, effect))
                return ApiResponse<SettlementEntitlementResult>.Fail("تنفيذ سابق بلا أثر مالي موثوق؛ لا يمكن إعادة ربطه بالتخمين");
            return ApiResponse<SettlementEntitlementResult>.Success(new(MapToDto(effect), true));
        }
        if (source.FinancialEntitlementID.HasValue)
            return ApiResponse<SettlementEntitlementResult>.Fail("بند غير منفذ يحمل رابطًا ماليًا غير متسق");
        if (retiree.ApprovalItem == null || retiree.ApprovalItem.IsDeleted || !retiree.ApprovalItem.IsProcessed || retiree.ApprovalItem.RankID is null or <= 0)
            return ApiResponse<SettlementEntitlementResult>.Fail("الإحالة الأصلية المعالجة ورتبتها مطلوبة للتطبيق الجديد");
        var baseline = await EnsureBaselineAsync(retiree, userId);
        if (!baseline.IsSuccess) return ApiResponse<SettlementEntitlementResult>.Fail(baseline.Message!);
        var day = SettlementExecutionRules.EffectiveFrom(appliedAtUtc);
        var history = await HistoryAsync(retireeId);
        var current = FinancialEntitlementQueries.LatestStarted(history, day) ?? baseline.Data!;
        if (await HasUnprovenExecutionAsync(retiree, current, history, appliedAtUtc))
            return ApiResponse<SettlementEntitlementResult>.Fail("توجد تسوية تاريخية مؤثرة بلا أثر مالي موثوق؛ تعذر إثبات الرتبة المرجعية");
        if (!current.RankID.HasValue)
            return ApiResponse<SettlementEntitlementResult>.Fail("رتبة الاستحقاق المرجعي التاريخي غير مثبتة؛ تعذر تقييم التسوية");
        var ranks = await _unitOfWork.Ranks.Query().AsNoTracking()
            .Where(r => r.RankID == current.RankID || r.RankID == source.ProcessedRankID).ToListAsync();
        var currentRank = ranks.FirstOrDefault(r => r.RankID == current.RankID);
        var rank = ranks.FirstOrDefault(r => r.RankID == source.ProcessedRankID);
        var rankDecision = PensionEntitlementRules.EvaluateSettlementRank(currentRank?.RankLevel, rank?.RankLevel);
        if (!rankDecision.IsAllowed) return ApiResponse<SettlementEntitlementResult>.Fail(rankDecision.Message!);
        var saved = await CreateSourceAsync(retiree, rank!, rank!.BaseSalary, day, userId,
            $"تسوية منفذة — قيد {itemId}", source.BatchID, history);
        return saved.IsSuccess
            ? ApiResponse<SettlementEntitlementResult>.Success(new(MapToDto(saved.Data!), false))
            : ApiResponse<SettlementEntitlementResult>.Fail(saved.Message!);
    }

    public async Task<ApiResponse<FinancialEntitlementDto>> CreateForFileAsync(int fileId, int userId)
    {
        RequireTransaction();
        var queries = await _access.ForCurrentOperationAsync();
        var file = await queries.Query(_unitOfWork.RetirementFiles)
            .FirstOrDefaultAsync(f => f.FileID == fileId && !f.IsDeleted);
        if (file == null) return ApiResponse<FinancialEntitlementDto>.Fail("الملف غير موجود ضمن نطاق الصلاحية");
        await _unitOfWork.LockRetireeEntitlementsAsync(file.RetireeID);
        if (!await queries.CanEditRetireeAsync(file.RetireeID)) throw new PensionMS.Core.Exceptions.BranchScopeAccessException();
        if (file.StatusID != FileStatusConstants.New || file.ReviewStatus != FileReviewStatus.None)
            return ApiResponse<FinancialEntitlementDto>.Fail("تهيئة الاستحقاق متاحة لفتح الملف الجديد فقط");
        var retiree = await queries.EditableRetirees().Include(r => r.ApprovalItem)
            .FirstOrDefaultAsync(r => r.RetireeID == file.RetireeID && !r.IsDeleted);
        if (retiree == null) return ApiResponse<FinancialEntitlementDto>.Fail("المتقاعد غير موجود");
        var pending = await _unitOfWork.SettlementItems.Query().AsNoTracking()
            .Where(s => !s.IsDeleted && s.ExecutedAt == null && (s.RetireeID == file.RetireeID || s.RetireeID == null && s.MilitaryNumber != null))
            .Select(s => new { s.RetireeID, s.MilitaryNumber }).ToListAsync();
        if (pending.Any(s => s.RetireeID == file.RetireeID || SettlementExecutionRules.MilitaryNumbersMatch(s.MilitaryNumber, retiree.MilitaryNumber)))
            return ApiResponse<FinancialEntitlementDto>.Fail("توجد تسوية معلقة؛ نفذها من مسار الوزارة أو التسويات قبل فتح الملف");
        var baseline = await EnsureBaselineAsync(retiree, userId);
        if (!baseline.IsSuccess) return ApiResponse<FinancialEntitlementDto>.Fail(baseline.Message!);
        var rows = (await HistoryAsync(retiree.RetireeID)).Where(e => !e.IsDeleted).ToList();
        var openingDay = PensionMS.Core.Time.YemenTime.LocalDate(new DateTimeOffset(DateTime.SpecifyKind(file.FileOpenDate, DateTimeKind.Utc)));
        var selected = FinancialEntitlementQueries.LatestStarted(rows, openingDay) ??
            rows.OrderBy(e => e.EffectiveDate).ThenBy(e => e.EntitlementID).FirstOrDefault();
        if (selected?.RankID == null)
            return ApiResponse<FinancialEntitlementDto>.Fail("رتبة الاستحقاق المحفوظ غير مثبتة؛ لا يمكن تخمين رتبة فتح الملف");
        if (await HasUnprovenExecutionAsync(retiree, selected, rows, file.FileOpenDate))
            return ApiResponse<FinancialEntitlementDto>.Fail("توجد تسوية منفذة مؤثرة لم يثبت أثرها المالي؛ تعذر فتح الملف");
        return ApiResponse<FinancialEntitlementDto>.Success(MapToDto(selected));
    }

    private async Task<bool> HasUnprovenExecutionAsync(Retiree retiree, FinancialEntitlement reference,
        IReadOnlyCollection<FinancialEntitlement> history, DateTime throughUtc)
    {
        var fromUtc = PensionMS.Core.Time.YemenTime.StartUtc(DateOnly.FromDateTime(reference.EffectiveDate));
        var sources = await _unitOfWork.SettlementItems.Query().AsNoTracking()
            .Where(s => !s.IsDeleted && s.ExecutedAt >= fromUtc && s.ExecutedAt <= throughUtc &&
                (s.RetireeID == retiree.RetireeID || s.RetireeID == null && s.MilitaryNumber != null))
            .Select(s => new { s.RetireeID, s.MilitaryNumber, s.FinancialEntitlementID, s.ProcessedRankID,
                s.ExecutedAt, s.ExecutedByUserID }).ToListAsync();
        return sources.Where(s => s.RetireeID == retiree.RetireeID || SettlementExecutionRules.MilitaryNumbersMatch(s.MilitaryNumber, retiree.MilitaryNumber))
            .Any(s => s.ExecutedByUserID == null || !HasMatchingSettlementEffect(retiree.RetireeID,
                s.ProcessedRankID, s.ExecutedAt!.Value,
                history.FirstOrDefault(e => e.EntitlementID == s.FinancialEntitlementID)));
    }

    private static bool HasMatchingSettlementEffect(int retireeId, int rankId, DateTime executedAtUtc,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] FinancialEntitlement? effect) =>
        effect != null && !effect.IsDeleted && effect.RetireeID == retireeId && effect.RankID == rankId &&
        effect.EffectiveDate.Date == SettlementExecutionRules.EffectiveFrom(executedAtUtc).ToDateTime(TimeOnly.MinValue);

    private async Task<ApiResponse<FinancialEntitlement>> EnsureBaselineAsync(Retiree retiree, int userId)
    {
        var history = await HistoryAsync(retiree.RetireeID);
        if (history.Count > 0)
        {
            var existing = history.Where(e => !e.IsDeleted).OrderBy(e => e.EffectiveDate).ThenBy(e => e.EntitlementID).FirstOrDefault();
            return existing == null
                ? ApiResponse<FinancialEntitlement>.Fail("السجل المالي السابق محذوف؛ لا يمكن إعادة إنشائه من راتب اليوم")
                : ApiResponse<FinancialEntitlement>.Success(existing);
        }
        var approval = retiree.ApprovalItem;
        if (approval == null || approval.IsDeleted || !approval.IsProcessed || approval.RankID is null or <= 0 ||
            !approval.RetirementDate.HasValue || approval.RetirementDate.Value == default)
            return ApiResponse<FinancialEntitlement>.Fail("الإحالة الأصلية المعالجة ورتبتها وتاريخ التقاعد مطلوبة");
        if (await _unitOfWork.SettlementItems.Query().IgnoreQueryFilters()
            .AnyAsync(s => s.RetireeID == retiree.RetireeID && s.ExecutedAt != null))
            return ApiResponse<FinancialEntitlement>.Fail("توجد تسوية تاريخية منفذة بلا سجل مالي؛ لا يمكن إعادة بناء التاريخ من راتب اليوم");
        var rank = await _unitOfWork.Ranks.Query().AsNoTracking().FirstOrDefaultAsync(r => r.RankID == approval.RankID);
        if (rank == null) return ApiResponse<FinancialEntitlement>.Fail("رتبة الإحالة الأصلية غير موجودة");
        if (!approval.Salary.HasValue || approval.Salary.Value <= 0)
            return ApiResponse<FinancialEntitlement>.Fail("راتب الإحالة مطلوب ويجب أن يكون أكبر من صفر لإنشاء الاستحقاق الأساسي");
        return await CreateSourceAsync(retiree, rank, approval.Salary.Value, approval.RetirementDate.Value, userId,
            $"المعاش الأساسي — كشف الإحالة رقم {approval.ApprovalItemID}", null, history);
    }

    private Task<List<FinancialEntitlement>> HistoryAsync(int retireeId) =>
        _unitOfWork.FinancialEntitlements.Query().IgnoreQueryFilters()
            .Where(e => e.RetireeID == retireeId).ToListAsync();

    private async Task<ApiResponse<FinancialEntitlement>> CreateSourceAsync(Retiree retiree, Rank rank, decimal amount, DateOnly day,
        int userId, string notes, int? batchId, List<FinancialEntitlement> history)
    {
        var decision = PensionEntitlementRules.EvaluateCreation(retiree.RetireeID, rank.RankID, amount, day, history);
        if (!decision.IsAllowed) return ApiResponse<FinancialEntitlement>.Fail(decision.Message!);
        var previous = history.FirstOrDefault(e => e.EntitlementID == decision.PreviousId);
        if (previous != null && previous.EndDate == null)
        {
            previous.EndDate = decision.PreviousEnd;
            previous.Notes = string.Join(" — ", new[] { previous.Notes, "استبدال باستحقاق لاحق" }.Where(s => !string.IsNullOrWhiteSpace(s)));
        }
        var next = history.Where(e => !e.IsDeleted && e.EffectiveDate.Date > day.ToDateTime(TimeOnly.MinValue))
            .OrderBy(e => e.EffectiveDate).FirstOrDefault();
        var row = new FinancialEntitlement { RetireeID = retiree.RetireeID, Retiree = retiree, RankID = rank.RankID,
            Amount = amount, EffectiveDate = day.ToDateTime(TimeOnly.MinValue),
            EndDate = next?.EffectiveDate.Date.AddDays(-1), Notes = notes, BatchID = batchId };
        await _unitOfWork.FinancialEntitlements.AddAsync(row);
        await _unitOfWork.SaveChangesAsync();
        await _auditService.LogAsync(userId, userId.ToString(), "ApplyFinancialEntitlement", nameof(FinancialEntitlement),
            row.EntitlementID, null, System.Text.Json.JsonSerializer.Serialize(new { row.EntitlementID, row.RetireeID, row.RankID, row.Amount, row.EffectiveDate, row.EndDate }));
        await NotifyFilesAsync(retiree.RetireeID, userId, "تحديث الاستحقاقات المالية", $"تم حفظ استحقاق مالي بمبلغ {row.Amount:N2}.");
        await _unitOfWork.SaveChangesAsync();
        return ApiResponse<FinancialEntitlement>.Success(row);
    }

    private void RequireTransaction()
    {
        if (!_unitOfWork.HasActiveTransaction) throw new InvalidOperationException("تطبيق الاستحقاق يتطلب معاملة نشطة يملكها المستدعي");
    }

    private async Task NotifyFilesAsync(int retireeId, int userId, string title, string message)
    {
        var queries = await _access.ForCurrentOperationAsync();
        var files = await queries.Query(_unitOfWork.RetirementFiles).Where(f => f.RetireeID == retireeId && !f.IsDeleted)
            .Select(f => f.FileID).ToListAsync();
        foreach (var fileId in files)
        {
            var receiver = await GetNotifyUserIdForFileAsync(fileId);
            if (receiver is > 0) await _notificationService.EnqueueAsync(new CreateNotificationDto
            {
                UserID = receiver.Value, ActorID = userId, Title = title, Message = message,
                Type = NotificationConstants.Types.Info, Category = NotificationConstants.Categories.Financial,
                Priority = NotificationConstants.Priorities.Normal, RelatedTableID = SystemTableConstants.RetirementFiles, RelatedRecordID = fileId
            });
        }
    }

    public Task<ApiResponse<bool>> EndAsync(int id, DateTime endDate, int userId) =>
        PensionMS.Infrastructure.Data.UnitOfWorkTransaction.ExecuteAsync(_unitOfWork, async () =>
        {
            var queries = await _access.ForCurrentOperationAsync();
            var owner = await queries.Query(_unitOfWork.FinancialEntitlements).AsNoTracking()
                .Where(e => e.EntitlementID == id && !e.IsDeleted).Select(e => (int?)e.RetireeID).FirstOrDefaultAsync();
            if (!owner.HasValue) return ApiResponse<bool>.Fail("الاستحقاق المالي غير موجود");
            await _unitOfWork.LockRetireeEntitlementsAsync(owner.Value);
            if (!await queries.CanEditRetireeAsync(owner.Value)) throw new PensionMS.Core.Exceptions.BranchScopeAccessException();
            var row = await queries.Query(_unitOfWork.FinancialEntitlements).FirstAsync(e => e.EntitlementID == id && e.RetireeID == owner && !e.IsDeleted);
            await _unitOfWork.FinancialEntitlements.ReloadAsync(row);
            if (row.EndDate != null) return ApiResponse<bool>.Fail("الاستحقاق منتهٍ أو مستبدل؛ لا يمكن إعادة إنهائه");
            if (endDate.Date < row.EffectiveDate.Date) return ApiResponse<bool>.Fail("تاريخ الانتهاء لا يمكن أن يسبق تاريخ السريان");
            row.EndDate = endDate.Date;
            row.Notes = string.Join(" — ", new[] { row.Notes, "إنهاء رسمي" }.Where(s => !string.IsNullOrWhiteSpace(s)));
            await _unitOfWork.SaveChangesAsync();
            await _auditService.LogAsync(userId, userId.ToString(), "EndFinancialEntitlement", nameof(FinancialEntitlement),
                id, null, System.Text.Json.JsonSerializer.Serialize(new { row.EndDate, row.Notes }));
            await NotifyFilesAsync(owner.Value, userId, "إنهاء استحقاق مالي", "تم تسجيل الإنهاء الرسمي للاستحقاق المالي.");
            await _unitOfWork.SaveChangesAsync();
            return ApiResponse<bool>.Success(true, "تم إنهاء الاستحقاق المالي");
        });

    public async Task<ApiResponse<List<FinancialEntitlementDto>>> SearchAsync(string query)
    {
        var queries = await _access.ForCurrentOperationAsync();
        var onDate = PensionMS.Core.Time.YemenTime.Today;
        if (string.IsNullOrWhiteSpace(query))
            return ApiResponse<List<FinancialEntitlementDto>>.Success(new List<FinancialEntitlementDto>());

        var s = query.Trim();

        var retireeIds = await queries.Query(_unitOfWork.Retirees)
            .AsNoTracking()
            .Where(r => !r.IsDeleted
                && (r.FullName.Contains(s)
                    || (r.MilitaryNumber != null && r.MilitaryNumber.Contains(s))
                    || (r.Phone != null && r.Phone.Contains(s))))
            .Select(r => r.RetireeID)
            .ToListAsync();

        var fileNumbers = await queries.Query(_unitOfWork.RetirementFiles)
            .AsNoTracking()
            .Where(f => !f.IsDeleted && f.FileNumber.Contains(s))
            .Select(f => new { f.FileNumber, f.RetireeID })
            .ToListAsync();

        var agentRetireeIds = await queries.Query(_unitOfWork.Agents)
            .AsNoTracking()
            .Where(a => !a.IsDeleted && a.FullName.Contains(s))
            .Join(queries.Query(_unitOfWork.RetirementFiles).Where(f => !f.IsDeleted),
                a => a.FileID, f => f.FileID, (a, f) => f.RetireeID)
            .Distinct()
            .ToListAsync();

        var allRetireeIds = retireeIds
            .Union(fileNumbers.Select(f => f.RetireeID))
            .Union(agentRetireeIds)
            .Distinct()
            .ToList();

        if (!allRetireeIds.Any())
            return ApiResponse<List<FinancialEntitlementDto>>.Success(new List<FinancialEntitlementDto>());

        var entitlements = await queries.Query(_unitOfWork.FinancialEntitlements)
            .AsNoTracking()
            .Where(e => allRetireeIds.Contains(e.RetireeID) && !e.IsDeleted)
            .Include(e => e.Retiree)
            .Include(e => e.Rank)
            .OrderByDescending(e => e.EffectiveDate)
            .ThenByDescending(e => e.EntitlementID)
            .ToListAsync();

        var fileDict = fileNumbers.ToDictionary(f => f.RetireeID, f => f.FileNumber);

        var agentDict = await queries.Query(_unitOfWork.Agents)
            .AsNoTracking()
            .Where(a => !a.IsDeleted && allRetireeIds.Contains(a.RetirementFile.RetireeID))
            .Join(queries.Query(_unitOfWork.RetirementFiles).Where(f => !f.IsDeleted),
                a => a.FileID, f => f.FileID, (a, f) => new { f.RetireeID, a.FullName, a.IsActive })
            .GroupBy(x => x.RetireeID)
            .ToDictionaryAsync(g => g.Key, g => g.OrderByDescending(x => x.IsActive).First().FullName);

        var mapped = MapHistory(entitlements, onDate).ToDictionary(e => e.EntitlementID);
        var dtos = entitlements.Select(e =>
        {
            var dto = mapped[e.EntitlementID];

            fileDict.TryGetValue(e.RetireeID, out var fileNum);
            dto.FileNumber = fileNum;

            if (e.Retiree != null)
            {
                dto.MilitaryNumber = e.Retiree.MilitaryNumber;
                dto.Phone = e.Retiree.Phone;
            }

            if (e.Retiree != null && fileNum != null)
            {
                agentDict.TryGetValue(e.RetireeID, out var agentName);
                dto.AgentName = agentName;
            }

            return dto;
        }).ToList();

        return ApiResponse<List<FinancialEntitlementDto>>.Success(dtos);
    }

    private async Task<int?> GetNotifyUserIdForFileAsync(int fileId)
    {
        var file = await _unitOfWork.RetirementFiles.Query()
            .AsNoTracking()
            .FirstOrDefaultAsync(f => f.FileID == fileId && !f.IsDeleted);
        if (file == null) return null;

        if (file.AssignedEmployeeID.HasValue && file.AssignedEmployeeID.Value > 0)
            return file.AssignedEmployeeID.Value;

        var creatorId = await _unitOfWork.AuditLogs.Query()
            .Where(a => a.TableID == SystemTableConstants.RetirementFiles && a.RecordID == fileId && a.Action == "Create")
            .Select(a => a.UserID)
            .FirstOrDefaultAsync();

        return creatorId;
    }

    private static FinancialEntitlementDto MapToDto(FinancialEntitlement e, bool isActive = false, DateOnly? onDate = null)
    {
        var state = PensionEntitlementRules.EvaluateReadState(e.EffectiveDate, e.EndDate, isActive,
            onDate ?? PensionMS.Core.Time.YemenTime.Today);
        return new()
        {
            EntitlementID = e.EntitlementID,
            RetireeID = e.RetireeID,
            RetireeFullName = e.Retiree?.FullName,
            RankID = e.RankID,
            RankName = e.Rank?.RankName,
            Amount = e.Amount,
            EffectiveDate = e.EffectiveDate,
            EndDate = e.EndDate,
            Notes = e.Notes,
            CreatedAt = e.CreatedAt,
            IsActive = state.IsActive,
            Status = state.Status
        };
    }

    private static List<FinancialEntitlementDto> MapHistory(List<FinancialEntitlement> rows, DateOnly onDate)
    {
        var activeIds = rows.GroupBy(e => e.RetireeID)
            .Select(g => FinancialEntitlementQueries.SelectForMonth(g, onDate)?.EntitlementID).ToHashSet();
        return rows.Select(e => MapToDto(e, activeIds.Contains(e.EntitlementID), onDate)).ToList();
    }
}
