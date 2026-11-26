using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using OfficeOpenXml;
using PensionMS.Infrastructure.Reporting.Exporters;
using PensionMS.Core.Constants;
using PensionMS.Core.DTOs.Accounting;
using PensionMS.Core.DTOs.Common;
using PensionMS.Core.DTOs.Financial;
using PensionMS.Core.DTOs.Settlements;
using PensionMS.Core.DTOs.Notifications;
using PensionMS.Core.Entities;
using PensionMS.Core.Interfaces;
using PensionMS.Core.Interfaces.Accounting;
using PensionMS.Core.Helpers;
using PensionMS.Core.Rules.Entitlements;
using PensionMS.Core.Time;

namespace PensionMS.Infrastructure.Services.Settlements;

public class SettlementService : ISettlementService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IAccessiblePensionRepository _access;
    private readonly ISettlementRepository _settlementRepository;
    private readonly IFinancialEntitlementService _financialEntitlementService;
    private readonly INotificationService _notificationService;
    private readonly IJournalEntryService _journalEntry;
    private readonly IImmutableAuditService _auditService;
    private readonly IMemoryCache _cache;
    private readonly IMissingDocumentService _missingDocumentService;
    private readonly ExcelReportExporter _excelExporter;

    public SettlementService(
        IUnitOfWork unitOfWork, 
        ISettlementRepository settlementRepository,
        IFinancialEntitlementService financialEntitlementService, 
        INotificationService notificationService,
        IJournalEntryService journalEntry,
        IImmutableAuditService auditService,
        IMemoryCache cache,
        IMissingDocumentService missingDocumentService,
        ExcelReportExporter excelExporter, IAccessiblePensionRepository access)
    {
        _access = access;
        _unitOfWork = unitOfWork;
        _settlementRepository = settlementRepository;
        _financialEntitlementService = financialEntitlementService;
        _notificationService = notificationService;
        _journalEntry = journalEntry;
        _auditService = auditService;
        _cache = cache;
        _missingDocumentService = missingDocumentService;
        _excelExporter = excelExporter;
    }

    // ═══════════════════════════════════════════════════════
    // DTOs داخلية لتحليل تقارير الفشل (بدلاً من dynamic)
    // ═══════════════════════════════════════════════════════
    private class FailureReportItem
    {
        public int Row { get; set; }
        public string MilNum { get; set; } = "";
        public string Name { get; set; } = "";
        public string CurRank { get; set; } = "";
        public string ProcRank { get; set; } = "";
        public string Reason { get; set; } = "";
    }



    // ── Batches ─────────────────────────────────────────

    public async Task<ApiResponse<List<SettlementBatchListDto>>> GetAllBatchesAsync()
    {
        var access = await _access.ForCurrentOperationAsync();
        if (!access.Scope.AllBranches) throw new PensionMS.Core.Exceptions.BranchScopeAccessException();
        var result = await _settlementRepository.GetAllBatchesAsync();
        return ApiResponse<List<SettlementBatchListDto>>.Success(result);
    }

    public async Task<ApiResponse<SettlementBatchListDto>> GetBatchByIdAsync(int id)
    {
        var access = await _access.ForCurrentOperationAsync();
        if (!access.Scope.AllBranches) throw new PensionMS.Core.Exceptions.BranchScopeAccessException();
        var result = await _settlementRepository.GetBatchByIdAsync(id);
        if (result == null) return ApiResponse<SettlementBatchListDto>.Fail("الكشف غير موجود");
        return ApiResponse<SettlementBatchListDto>.Success(result);
    }

    public async Task<ApiResponse<SettlementBatchListDto>> CreateBatchAsync(CreateSettlementBatchDto dto, int userId)
    {
        var access = await _access.ForCurrentOperationAsync();
        if (!access.Scope.AllBranches) throw new PensionMS.Core.Exceptions.BranchScopeAccessException();
        // التحقق من عدم تكرار رقم الكشف
        var existing = await _settlementRepository.IsBatchNumberExistsAsync(dto.BatchNumber);

        if (existing)
            return ApiResponse<SettlementBatchListDto>.Fail("رقم الكشف مستخدم مسبقاً");

        var batch = new SettlementsBatch
        {
            BatchNumber = dto.BatchNumber,
            ReceivedDate = dto.ReceivedDate ?? SystemTime.UtcNow,
            Description = dto.Description,
            CreatedByUserID = userId,
            Status = BatchStatusConstants.New,
            TotalCount = 0,
            TotalAmount = 0,
            CreatedAt = SystemTime.UtcNow
        };

        await _unitOfWork.SettlementsBatches.AddAsync(batch);
        await _unitOfWork.SaveChangesAsync();

        // إرسال إشعار — يُعزل فشله عن العملية الرئيسية
        try
        {
            await _notificationService.NotifyRoleAsync("Auditor", new CreateNotificationDto
            {
                UserID = 0,
                Title = "كشف تسوية جديد",
                Message = $"تم إنشاء كشف تسوية جديد برقم ({batch.BatchNumber}) بانتظار المراجعة.",
                Type = NotificationConstants.Types.Info,
                Category = NotificationConstants.Categories.Financial,
                Priority = NotificationConstants.Priorities.Normal,
                ActorID = userId,
                RelatedRecordID = batch.BatchID
            });
        }
        catch (Exception ex)
        {
            // تسجيل الخطأ دون إفساد الاستجابة
            // _logger.LogWarning(ex, "فشل إرسال إشعار المراجعين للكشف {BatchId}", batch.BatchID);
        }

        var result = await GetBatchByIdAsync(batch.BatchID);
        return ApiResponse<SettlementBatchListDto>.Success(result.Data!, "تم إنشاء الكشف بنجاح");
    }

    public async Task<ApiResponse<int>> ImportExcelAsync(int batchId, ImportSettlementExcelDto dto, int userId)
    {
        var access = await _access.ForCurrentOperationAsync();
        if (!access.Scope.AllBranches) throw new PensionMS.Core.Exceptions.BranchScopeAccessException();
        var ownsTransaction = !_unitOfWork.HasActiveTransaction;
        if (ownsTransaction) await _unitOfWork.BeginTransactionAsync();
        try
        {
            var result = await ImportExcelCoreAsync(batchId, dto, userId);
            if (!result.IsSuccess)
            {
                if (ownsTransaction) await _unitOfWork.RollbackAsync();
                return result;
            }

            if (ownsTransaction) await _unitOfWork.CommitAsync();
            return result;
        }
        catch (Exception)
        {
            if (ownsTransaction) await _unitOfWork.RollbackAsync();
            return ApiResponse<int>.Fail("تعذر إكمال استيراد كشف التسوية وتحديث الاستحقاقات المالية");
        }
    }

    private async Task<ApiResponse<int>> ImportExcelCoreAsync(int batchId, ImportSettlementExcelDto dto, int userId)
    {
        var access = await _access.ForCurrentOperationAsync();
        if (!access.Scope.AllBranches) throw new PensionMS.Core.Exceptions.BranchScopeAccessException();
        // ── التحققات الأولية من الملف ──
        if (dto.File == null || dto.File.Length == 0)
            return ApiResponse<int>.Fail("الملف مطلوب");

        if (!dto.File.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
            return ApiResponse<int>.Fail("يجب أن يكون الملف بصيغة .xlsx");

        const long maxFileSize = 10 * 1024 * 1024; // 10 MB
        if (dto.File.Length > maxFileSize)
            return ApiResponse<int>.Fail("حجم الملف يتجاوز الحد المسموح (10 ميجابايت)");

        if (string.IsNullOrWhiteSpace(dto.DecisionNumber))
            return ApiResponse<int>.Fail("رقم القرار مطلوب");

        var batch = await _unitOfWork.SettlementsBatches.GetByIdAsync(batchId);
        if (batch == null || batch.IsDeleted)
            return ApiResponse<int>.Fail("الكشف غير موجود");

        // ── بوابة الكشف المعتمد ──
        // الاعتماد يرحّل قيداً محاسبياً على batch.TotalAmount. أي استيراد بعده يعيد حساب
        // الإجمالي فينتج دفتر أستاذ غير مطابق. الرفض قبل أي تعديل على القرار أو البنود.
        if (IsBatchFinanciallyLocked(batch.Status))
            return ApiResponse<int>.Fail(
                "لا يمكن استيراد بيانات إضافية إلى كشف معتمد مالياً ومحاسبياً");

        // ── قرار التسوية ──
        var decision = await _unitOfWork.SettlementDecisions.Query()
            .FirstOrDefaultAsync(d => d.DecisionNumber == dto.DecisionNumber && !d.IsDeleted);

        if (decision == null)
        {
            decision = new SettlementDecision
            {
                DecisionNumber = dto.DecisionNumber,
                DecisionDate = dto.DecisionDate ?? SystemTime.UtcNow,
                DecisionType = dto.DecisionType,
                Notes = dto.Notes,
                CreatedByUserID = userId,
                CreatedAt = SystemTime.UtcNow
            };
            await _unitOfWork.SettlementDecisions.AddAsync(decision);
            await _unitOfWork.SaveChangesAsync();
        }

        // ── قراءة Excel ──
        ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
        using var stream = dto.File.OpenReadStream();
        using var package = new ExcelPackage(stream);

        if (package.Workbook.Worksheets.Count == 0)
            return ApiResponse<int>.Fail("الملف لا يحتوي على أي ورقة عمل");

        var worksheet = package.Workbook.Worksheets[0];
        int rowCount = worksheet.Dimension?.Rows ?? 0;

        if (rowCount < 2)
            return ApiResponse<int>.Fail("الملف فارغ أو لا يحتوي على بيانات");

        // ── تحميل الرتب في قاموس مُجهَّز (Normalization مرة واحدة) ──
        var rankList = await _unitOfWork.Ranks.Query().AsNoTracking().ToListAsync();
        var ranks = rankList
            .Select(r => new { Normalized = NormalizeText(r.RankName), Rank = r })
            .Where(x => x.Normalized != null)
            .ToDictionary(x => x.Normalized!, x => x.Rank, StringComparer.OrdinalIgnoreCase);

        var importedNumbers = Enumerable.Range(2, rowCount - 1)
            .Select(row => StringHelpers.NormalizeDigits(worksheet.Cells[row, 2].Value?.ToString()))
            .Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!).Distinct().OrderBy(n => n, StringComparer.Ordinal);
        foreach (var number in importedNumbers) await _unitOfWork.LockMilitaryNumberAsync(number);
        // هوية المطابقة هي المتقاعد؛ الإحالة تابعة له وليست مسار مطابقة مستقلاً.
        var allRetirees = await _unitOfWork.Retirees.Query().IgnoreQueryFilters().AsNoTracking()
            .Where(r => r.MilitaryNumber != null && r.MilitaryNumber != "")
            .ToListAsync();
        var retireeByMilNum = allRetirees.ToLookup(r => StringHelpers.NormalizeDigits(r.MilitaryNumber)!, StringComparer.Ordinal);

        // ── تحميل البنود الموجودة مسبقاً في هذا الكشف ──
        var existingBatchItems = await _unitOfWork.SettlementItems.Query()
            .AsNoTracking()
            .Where(s => s.BatchID == batchId)
            .Select(s => new { s.RetireeID, s.MilitaryNumber })
            .ToListAsync();

        var currentBatchRetireeIds = new HashSet<int>(
            existingBatchItems.Where(x => x.RetireeID != null).Select(x => x.RetireeID!.Value));
        var currentBatchMilNums = new HashSet<string>(
            existingBatchItems.Where(x => !string.IsNullOrEmpty(x.MilitaryNumber)).Select(x => x.MilitaryNumber!),
            StringComparer.OrdinalIgnoreCase);

        // ── دمج تقرير الفشل القديم (للحفاظ على الأخطاء من الملفات السابقة) ──
        var existingFailures = new Dictionary<int, FailureReportItem>();
        if (!string.IsNullOrEmpty(batch.FailureReportJson))
        {
            try
            {
                var oldList = System.Text.Json.JsonSerializer.Deserialize<List<FailureReportItem>>(batch.FailureReportJson);
                if (oldList != null)
                    foreach (var f in oldList)
                        existingFailures[f.Row] = f;
            }
            catch
            {
                // تجاهل JSON تالف
            }
        }

        int importedCount = 0;
        int skippedEmpty = 0;
        int skippedFileDuplicate = 0;
        int skippedDbDuplicate = 0;
        int failedRank = 0;
        int failedTechnical = 0;
        int trailingEmptyRows = 0;
        var failedRowsDetails = new List<string>();
        var missingRanks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        decimal totalAmount = 0;
        var executionQueue = new List<SettlementItem>();
        var processedInFileMilNums = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int row = 2; row <= rowCount; row++)
        {
            string militaryNumber = "";
            string fullName = "";
            string currentRankName = "";
            string processedRankName = "";

            try
            {
                militaryNumber = StringHelpers.NormalizeDigits(worksheet.Cells[row, 2].Value?.ToString());
                currentRankName = worksheet.Cells[row, 3].Value?.ToString()?.Trim() ?? "";
                fullName = worksheet.Cells[row, 4].Value?.ToString()?.Trim() ?? "";
                processedRankName = worksheet.Cells[row, 5].Value?.ToString()?.Trim() ?? "";

                // 0) صف فارغ تماماً (جميع الأعمدة) — لا يُحتسب في SourceRowsCount ولا يُسجل
                bool isCompletelyEmpty = string.IsNullOrWhiteSpace(worksheet.Cells[row, 1].Value?.ToString())
                    && string.IsNullOrWhiteSpace(militaryNumber)
                    && string.IsNullOrWhiteSpace(currentRankName)
                    && string.IsNullOrWhiteSpace(fullName)
                    && string.IsNullOrWhiteSpace(processedRankName);
                if (isCompletelyEmpty)
                {
                    trailingEmptyRows++;
                    continue;
                }

                if (string.IsNullOrWhiteSpace(militaryNumber))
                {
                    skippedEmpty++;
                    var reason = "رقم عسكري فارغ";
                    failedRowsDetails.Add($"صف {row}: {fullName} — {reason}");
                    existingFailures[row] = new FailureReportItem
                    {
                        Row = row,
                        MilNum = "",
                        Name = fullName,
                        CurRank = currentRankName,
                        ProcRank = processedRankName,
                        Reason = reason
                    };
                    continue;
                }

                // 1) تكرار داخل الملف نفسه
                if (processedInFileMilNums.Contains(militaryNumber))
                {
                    skippedFileDuplicate++;
                    var dupItem = new FailureReportItem
                    {
                        Row = row,
                        MilNum = militaryNumber,
                        Name = fullName,
                        CurRank = currentRankName,
                        ProcRank = processedRankName,
                        Reason = "مكرر داخل ملف Excel نفسه"
                    };
                    existingFailures[row] = dupItem;
                    failedRowsDetails.Add($"صف {row}: {fullName} ({militaryNumber}) — مكرر داخل الملف");
                    continue;
                }
                processedInFileMilNums.Add(militaryNumber);

                var normalizedCurrent = NormalizeText(currentRankName);
                var normalizedProcessed = NormalizeText(processedRankName);
                ranks.TryGetValue(normalizedCurrent ?? "", out var currentRank);
                ranks.TryGetValue(normalizedProcessed ?? "", out var processedRank);

                if (currentRank == null || processedRank == null)
                {
                    failedRank++;
                    var reason = (currentRank == null ? $"رتبة حالية غير معروفة ({currentRankName})" : "") +
                                 (currentRank == null && processedRank == null ? " | " : "") +
                                 (processedRank == null ? $"رتبة معالجة غير معروفة ({processedRankName})" : "");

                    failedRowsDetails.Add($"صف {row}: {fullName} ({militaryNumber}) — {reason}");
                    existingFailures[row] = new FailureReportItem
                    {
                        Row = row,
                        MilNum = militaryNumber,
                        Name = fullName,
                        CurRank = currentRankName,
                        ProcRank = processedRankName,
                        Reason = reason
                    };

                    if (currentRank == null && !string.IsNullOrWhiteSpace(currentRankName)) missingRanks.Add(currentRankName);
                    if (processedRank == null && !string.IsNullOrWhiteSpace(processedRankName)) missingRanks.Add(processedRankName);
                    continue;
                }

                var matches = retireeByMilNum[militaryNumber].Take(2).ToList();
                if (matches.Count > 1) return ApiResponse<int>.Fail("الرقم العسكري يطابق أكثر من متقاعد؛ لم ينفذ الاستيراد");
                var retiree = matches.SingleOrDefault();
                if (retiree?.IsDeleted == true) return ApiResponse<int>.Fail("هوية الرقم العسكري محذوفة؛ تعذر تنفيذ الاستيراد");

                // 2) تكرار في قاعدة البيانات (نفس الكشف)
                bool isDbDuplicate = (retiree != null && currentBatchRetireeIds.Contains(retiree.RetireeID))
                                     || currentBatchMilNums.Contains(militaryNumber);
                if (isDbDuplicate)
                {
                    skippedDbDuplicate++;
                    var reason = "موجود مسبقاً في الكشف";
                    failedRowsDetails.Add($"صف {row}: {fullName} ({militaryNumber}) — {reason}");
                    existingFailures[row] = new FailureReportItem
                    {
                        Row = row,
                        MilNum = militaryNumber,
                        Name = fullName,
                        CurRank = currentRankName,
                        ProcRank = processedRankName,
                        Reason = reason
                    };
                    continue;
                }

                var retireeId = retiree?.RetireeID;

                var item = new SettlementItem
                {
                    BatchID = batchId,
                    SerialNumber = int.TryParse(worksheet.Cells[row, 1].Value?.ToString(), out int sr) ? sr : 0,
                    ApprovalItemID = retiree?.ApprovalItemID,
                    RetireeID = retireeId,
                    MilitaryNumber = militaryNumber,
                    FullName = fullName,
                    CurrentRankID = currentRank.RankID,
                    ProcessedRankID = processedRank.RankID,
                    DecisionID = decision.DecisionID,
                    Notes = null,
                    CreatedAt = SystemTime.UtcNow,
                    CreatedByUserID = userId
                };

                await _unitOfWork.SettlementItems.AddAsync(item);
                if (retiree != null)
                    currentBatchRetireeIds.Add(retiree.RetireeID);
                currentBatchMilNums.Add(militaryNumber);
                totalAmount += processedRank.BaseSalary;
                importedCount++;

                var keysToRemove = existingFailures.Where(kv =>
                    (!string.IsNullOrEmpty(kv.Value.MilNum) && kv.Value.MilNum.Equals(militaryNumber, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrEmpty(kv.Value.Name) && !string.IsNullOrEmpty(fullName) && kv.Value.Name.Equals(fullName, StringComparison.OrdinalIgnoreCase)) ||
                    kv.Key == row
                ).Select(kv => kv.Key).ToList();
                foreach (var k in keysToRemove) existingFailures.Remove(k);

                if (retireeId != null)
                {
                    executionQueue.Add(item);
                }
            }
            catch (Exception ex)
            {
                failedTechnical++;
                var errMsg = $"خطأ تقني: {ex.Message}";
                failedRowsDetails.Add($"صف {row}: {fullName} ({militaryNumber}) — {errMsg}");
                existingFailures[row] = new FailureReportItem
                {
                    Row = row,
                    MilNum = militaryNumber,
                    Name = fullName,
                    CurRank = currentRankName,
                    ProcRank = processedRankName,
                    Reason = errMsg
                };
            }
        }

        // ── حفظ البنود أولاً ──
        // الإجماليات تُشتق من البنود المخزنة، فلا تُحسب قبل flush ولا تُضاف عبر +=.
        try
        {
            await _unitOfWork.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            return ApiResponse<int>.Fail("خطأ في حفظ البيانات. يرجى المحاولة لاحقاً");
        }

        // ── تحديث إحصائيات الكشف ──
        await RecalculateBatchTotalsAsync(batch);

        int actualDataRowsInFile = Math.Max(0, rowCount - 1 - trailingEmptyRows);
        if (actualDataRowsInFile > batch.SourceRowsCount)
            batch.SourceRowsCount = actualDataRowsInFile;

        var mergedFailures = existingFailures.Values.ToList();
        if (mergedFailures.Count == 0 || batch.TotalCount >= batch.SourceRowsCount)
        {
            batch.FailureReportJson = null;
            batch.SkippedCount = 0;
            batch.SourceRowsCount = batch.TotalCount;
        }
        else
        {
            batch.FailureReportJson = System.Text.Json.JsonSerializer.Serialize(mergedFailures);
            batch.SkippedCount = mergedFailures.Count;
        }

        if (batch.Status == BatchStatusConstants.New) batch.Status = BatchStatusConstants.Imported;
        _unitOfWork.SettlementsBatches.Update(batch);

        try
        {
            await _unitOfWork.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            return ApiResponse<int>.Fail("خطأ في حفظ البيانات. يرجى المحاولة لاحقاً");
        }

        foreach (var item in executionQueue.OrderBy(i => i.RetireeID)
            .ThenBy(i => rankList.First(r => r.RankID == i.ProcessedRankID).RankLevel))
        {
            var executed = await ExecuteItemCoreAsync(item.SettlementItemID, item.RetireeID!.Value, userId);
            if (!executed.IsSuccess) return ApiResponse<int>.Fail(executed.Message!);
        }

        // ── بناء رسالة الاستجابة ──
        var message = $"تم استيراد {importedCount} بند وربطهم بالقرار {dto.DecisionNumber}";
        if (skippedEmpty > 0)
            message += $" | فشل {skippedEmpty} صف (رقم عسكري فارغ)";
        if (skippedFileDuplicate > 0)
            message += $" | تم تخطي {skippedFileDuplicate} بند (مكرر داخل الملف)";
        if (skippedDbDuplicate > 0)
            message += $" | تم تخطي {skippedDbDuplicate} بند (مكرر في الكشف)";
        if (failedRank > 0)
            message += $" | فشل {failedRank} صف (رتب غير معروفة)";
        if (failedTechnical > 0)
            message += $" | فشل {failedTechnical} صف (أخطاء تقنية)";

        if (failedRowsDetails.Count > 0)
        {
            message += $" | التفاصيل: {string.Join(" ، ", failedRowsDetails.Take(15))}";
            if (failedRowsDetails.Count > 15) message += " ... وغيرها";
        }

        if (failedRowsDetails.Count > 0)
        {
            try
            {
                await _notificationService.NotifyRoleAsync("Auditor", new CreateNotificationDto
                {
                    UserID = 0,
                    Title = "تحذير: أخطاء في استيراد كشف تسوية",
                    Message = $"تم استيراد كشف التسوية رقم ({batch.BatchNumber}) مع وجود {failedRowsDetails.Count} خطأ. يرجى مراجعة تقرير الفشل.", 
                    Type = NotificationConstants.Types.Warning,
                    Category = NotificationConstants.Categories.Financial,
                    Priority = NotificationConstants.Priorities.Normal,
                    ActorID = userId,
                    RelatedRecordID = batch.BatchID
                });
            }
            catch { }
        }

        var response = ApiResponse<int>.Success(importedCount, message);
        if (missingRanks.Count > 0)
            response.Errors = missingRanks.ToList();

        return response;
    }

    public async Task<ApiResponse<List<SettlementItemDto>>> GetBatchItemsAsync(int batchId)
    {
        var access = await _access.ForCurrentOperationAsync();
        if (!access.Scope.AllBranches) throw new PensionMS.Core.Exceptions.BranchScopeAccessException();
        var result = await _settlementRepository.GetBatchItemsAsync(batchId);
        return ApiResponse<List<SettlementItemDto>>.Success(result);
    }

    public Task<ApiResponse<bool>> ApproveBatchAsync(int id, int userId) =>
        PensionMS.Infrastructure.Data.UnitOfWorkTransaction.ExecuteAsync(_unitOfWork, () => ApproveBatchCoreAsync(id, userId));

    private async Task<ApiResponse<bool>> ApproveBatchCoreAsync(int id, int userId)
    {
        var access = await _access.ForCurrentOperationAsync();
        if (!access.Scope.AllBranches) throw new PensionMS.Core.Exceptions.BranchScopeAccessException();
        var batch = await _unitOfWork.SettlementsBatches.GetByIdAsync(id);
        if (batch == null || batch.IsDeleted)
            return ApiResponse<bool>.Fail("الكشف غير موجود");

        if (IsBatchFinanciallyLocked(batch.Status))
            return ApiResponse<bool>.Fail("الكشف معتمد بالفعل");

        // بوابة الاعتماد: لا يُرحَّل قيد على أساس كشف لم يُستورد أو ناقص أو يحمل أخطاء مفتوحة.
        if (batch.Status != BatchStatusConstants.Imported)
            return ApiResponse<bool>.Fail("لا يمكن اعتماد كشف لم يتم استيراد بياناته بعد");

        if (batch.TotalCount <= 0)
            return ApiResponse<bool>.Fail("لا يمكن اعتماد كشف لا يحتوي على أي بند");

        if (!string.IsNullOrEmpty(batch.FailureReportJson))
            return ApiResponse<bool>.Fail("لا يمكن اعتماد كشف يحتوي على أخطاء استيراد لم تُعالج");

        batch.Status = BatchStatusConstants.Approved;
        batch.UpdatedAt = SystemTime.UtcNow;
        _unitOfWork.SettlementsBatches.Update(batch);

        // Accounting: end-of-service compensation entry
        var periodId = await _journalEntry.GetPeriodIdForDateAsync(batch.UpdatedAt.Value);
        var accResult = await _journalEntry.CreateIntegrationEntryAsync(new FinancialOperationRequestDto
        {
            OperationType = FinancialOperationType.EndOfServiceBonus,
            Amount = batch.TotalAmount,
            PeriodID = periodId,
            OperationDate = batch.UpdatedAt.Value,
            Description = $"تعويضات نهاية خدمة — كشف رقم {batch.BatchNumber}",
            SourceReferenceID = batch.BatchID
        }, userId);

        if (!accResult.IsSuccess)
        {
            return ApiResponse<bool>.Fail(accResult.Message);
        }

        await _notificationService.EnqueueRoleAsync("Accountant", new CreateNotificationDto
            {
                UserID = 0,
                Title = "اعتماد كشف تسوية",
                Message = $"تم اعتماد كشف التسوية رقم ({batch.BatchNumber}) وهو جاهز الآن لعمليات الصرف.",
                Type = NotificationConstants.Types.Success,
                Category = NotificationConstants.Categories.Financial,
                Priority = NotificationConstants.Priorities.High,
                ActorID = userId,
                RelatedRecordID = batch.BatchID
        });
        await _unitOfWork.SaveChangesAsync();

        return ApiResponse<bool>.Success(true, "تم اعتماد الكشف بنجاح");
    }

    // ── Decisions (primary UI flow) ─────────────────────

    public async Task<ApiResponse<PagedResult<SettlementDecisionDto>>> GetAllDecisionsAsync(int page, int pageSize, string? searchTerm = null)
    {
        var access = await _access.ForCurrentOperationAsync();
        if (!access.Scope.AllBranches) throw new PensionMS.Core.Exceptions.BranchScopeAccessException();
        var result = await _settlementRepository.GetDecisionsPagedAsync(page, pageSize, searchTerm);
        return ApiResponse<PagedResult<SettlementDecisionDto>>.Success(result);
    }

    public async Task<ApiResponse<SettlementDecisionDto>> GetDecisionByIdAsync(int decisionId)
    {
        var access = await _access.ForCurrentOperationAsync();
        if (!access.Scope.AllBranches) throw new PensionMS.Core.Exceptions.BranchScopeAccessException();
        var result = await _settlementRepository.GetDecisionByIdAsync(decisionId);
        if (result == null) return ApiResponse<SettlementDecisionDto>.Fail("القرار غير موجود");
        return ApiResponse<SettlementDecisionDto>.Success(result);
    }

    public async Task<ApiResponse<PagedResult<SettlementItemDto>>> GetDecisionItemsAsync(int decisionId, int page, int pageSize, string? searchTerm = null)
    {
        var access = await _access.ForCurrentOperationAsync();
        if (!access.Scope.AllBranches) throw new PensionMS.Core.Exceptions.BranchScopeAccessException();
        var result = await _settlementRepository.GetDecisionItemsPagedAsync(decisionId, page, pageSize, searchTerm);
        return ApiResponse<PagedResult<SettlementItemDto>>.Success(result);
    }

    public Task<ApiResponse<SettlementDecisionDto>> CreateDecisionWithExcelAsync(
        ImportSettlementExcelDto dto, int userId) =>
        PensionMS.Infrastructure.Data.UnitOfWorkTransaction.ExecuteAsync(_unitOfWork,
            () => CreateDecisionWithExcelCoreAsync(dto, userId));

    private async Task<ApiResponse<SettlementDecisionDto>> CreateDecisionWithExcelCoreAsync(
        ImportSettlementExcelDto dto, int userId)
    {
        var access = await _access.ForCurrentOperationAsync();
        if (!access.Scope.AllBranches) throw new PensionMS.Core.Exceptions.BranchScopeAccessException();
        if (string.IsNullOrWhiteSpace(dto.DecisionNumber))
            return ApiResponse<SettlementDecisionDto>.Fail("رقم القرار مطلوب");

        var batchNumber = $"{dto.DecisionNumber}-{PensionMS.Core.Time.YemenTime.Now:yyyyMMddHHmmss}";
        var batch = new SettlementsBatch
        {
            BatchNumber = batchNumber,
            ReceivedDate = dto.DecisionDate ?? SystemTime.UtcNow,
            Description = $"كشف القرار {dto.DecisionNumber}",
            CreatedByUserID = userId,
            Status = BatchStatusConstants.New,
            TotalCount = 0,
            TotalAmount = 0,
            CreatedAt = SystemTime.UtcNow
        };
        await _unitOfWork.SettlementsBatches.AddAsync(batch);

        try
        {
            await _unitOfWork.SaveChangesAsync();
        }
        catch (Microsoft.EntityFrameworkCore.DbUpdateException)
        {
            return ApiResponse<SettlementDecisionDto>.Fail("خطأ في إنشاء الكشف. يرجى المحاولة لاحقاً");
        }

        var importResult = await ImportExcelAsync(batch.BatchID, dto, userId);
        if (!importResult.IsSuccess)
            return ApiResponse<SettlementDecisionDto>.Fail(importResult.Message ?? "فشل الاستيراد");

        var decision = await _unitOfWork.SettlementDecisions.Query()
            .AsNoTracking()
            .Where(d => d.DecisionNumber == dto.DecisionNumber && !d.IsDeleted)
            .OrderByDescending(d => d.CreatedAt)
            .FirstOrDefaultAsync();

        if (decision == null)
            return ApiResponse<SettlementDecisionDto>.Fail("خطأ في إنشاء القرار");

        var resultResponse = await GetDecisionByIdAsync(decision.DecisionID);
        if (!resultResponse.IsSuccess || resultResponse.Data == null)
            return ApiResponse<SettlementDecisionDto>.Fail(resultResponse.Message ?? "تعذر قراءة القرار بعد الاستيراد");

        var finalResponse = ApiResponse<SettlementDecisionDto>.Success(resultResponse.Data, importResult.Message);
        finalResponse.Errors = importResult.Errors;
        return finalResponse;
    }

    public async Task<ApiResponse<List<SettlementDecisionDto>>> GetBatchDecisionsAsync(int batchId)
    {
        var access = await _access.ForCurrentOperationAsync();
        if (!access.Scope.AllBranches) throw new PensionMS.Core.Exceptions.BranchScopeAccessException();
        var result = await _settlementRepository.GetBatchDecisionsAsync(batchId);
        return ApiResponse<List<SettlementDecisionDto>>.Success(result);
    }

    public Task<ApiResponse<SettlementDecisionDto>> CreateDecisionAsync(
        int batchId, CreateSettlementDecisionDto dto, int userId) =>
        PensionMS.Infrastructure.Data.UnitOfWorkTransaction.ExecuteAsync(_unitOfWork, () => CreateDecisionCoreAsync(batchId, dto, userId));

    private async Task<ApiResponse<SettlementDecisionDto>> CreateDecisionCoreAsync(
        int batchId, CreateSettlementDecisionDto dto, int userId)
    {
        var access = await _access.ForCurrentOperationAsync();
        if (!access.Scope.AllBranches) throw new PensionMS.Core.Exceptions.BranchScopeAccessException();
        if (string.IsNullOrWhiteSpace(dto.DecisionNumber))
            return ApiResponse<SettlementDecisionDto>.Fail("رقم القرار مطلوب");

        if (dto.ItemIDs == null || dto.ItemIDs.Count == 0)
            return ApiResponse<SettlementDecisionDto>.Fail("يجب اختيار بند واحد على الأقل");

        var items = await _unitOfWork.SettlementItems.Query()
            .Where(i => !i.IsDeleted && dto.ItemIDs.Contains(i.SettlementItemID) && i.BatchID == batchId)
            .ToListAsync();

        if (items.Count != dto.ItemIDs.Count)
            return ApiResponse<SettlementDecisionDto>.Fail("بعض البنود غير موجودة في هذا الكشف");

        if (items.Any(i => i.DecisionID.HasValue || i.ExecutedAt.HasValue))
            return ApiResponse<SettlementDecisionDto>.Fail("لا يمكن تغيير قرار بند مرتبط أو منفذ");

        var decision = new SettlementDecision
        {
            DecisionNumber = dto.DecisionNumber,
            DecisionDate = dto.DecisionDate ?? SystemTime.UtcNow,
            DecisionType = dto.DecisionType,
            Notes = dto.Notes,
            CreatedByUserID = userId,
            CreatedAt = SystemTime.UtcNow
        };

        await _unitOfWork.SettlementDecisions.AddAsync(decision);
        await _unitOfWork.SaveChangesAsync();

        foreach (var item in items)
        {
            item.DecisionID = decision.DecisionID;
            item.UpdatedAt = SystemTime.UtcNow;
            item.UpdatedByUserID = userId;
            _unitOfWork.SettlementItems.Update(item);
        }
        await _unitOfWork.SaveChangesAsync();

        var result = new SettlementDecisionDto
        {
            DecisionID = decision.DecisionID,
            DecisionNumber = decision.DecisionNumber,
            DecisionDate = decision.DecisionDate,
            DecisionType = decision.DecisionType,
            Notes = decision.Notes,
            ItemCount = items.Count,
            CreatedAt = decision.CreatedAt
        };

        return ApiResponse<SettlementDecisionDto>.Success(result, "تم إنشاء القرار وربط البنود بنجاح");
    }

    public async Task<ApiResponse<bool>> ExecuteItemAsync(ExecuteSettlementItemDto dto, int userId)
    {
        var access = await _access.ForPermissionAsync("Settlement.Manage");
        if (!access.Scope.AllBranches) throw new PensionMS.Core.Exceptions.BranchScopeAccessException();
        return await PensionMS.Infrastructure.Data.UnitOfWorkTransaction.ExecuteAsync(_unitOfWork,
            () => ExecuteItemCoreAsync(dto.SettlementItemID, dto.RetireeID, userId));
    }

    public async Task<ApiResponse<int>> ExecuteMatchingItemsAsync(int retireeId, int userId)
    {
        if (!_unitOfWork.HasActiveTransaction)
            throw new InvalidOperationException("تنفيذ التسويات أثناء معالجة الإحالة يتطلب معاملة نشطة");
        var access = await _access.ForPermissionAsync("Ministry.Manage");
        await _unitOfWork.LockRetireeEntitlementsAsync(retireeId);
        var retiree = await access.EditableRetirees()
            .FirstOrDefaultAsync(r => r.RetireeID == retireeId && !r.IsDeleted);
        if (retiree == null) return ApiResponse<int>.Fail("المتقاعد غير موجود ضمن نطاق العملية");
        var number = StringHelpers.NormalizeDigits(retiree.MilitaryNumber);
        if (string.IsNullOrWhiteSpace(number)) return ApiResponse<int>.Fail("الرقم العسكري للمتقاعد مطلوب");
        // لا تستخدم الإحالة لاختيار البنود. تبقى قيمة رقم المصدر محفوظة كما وردت.
        var candidates = await _unitOfWork.SettlementItems.Query()
            .Where(i => !i.IsDeleted && i.ExecutedAt == null &&
                (i.RetireeID == retireeId || i.RetireeID == null && i.MilitaryNumber != null))
            .OrderBy(i => i.ProcessedRank.RankLevel)
            .Select(i => new { i.SettlementItemID, i.MilitaryNumber }).ToListAsync();
        var ids = candidates.Where(i => SettlementExecutionRules.MilitaryNumbersMatch(i.MilitaryNumber, number))
            .Select(i => i.SettlementItemID).ToList();
        foreach (var id in ids)
        {
            var executed = await ExecuteItemCoreAsync(id, retireeId, userId, "Ministry.Manage");
            if (!executed.IsSuccess) return ApiResponse<int>.Fail(executed.Message!);
        }
        return ApiResponse<int>.Success(ids.Count);
    }

    private async Task<ApiResponse<bool>> ExecuteItemCoreAsync(int itemId, int retireeId, int userId, string permission = "Settlement.Manage")
    {
        // نفس القفل لكل المداخل حتى لا يتكرر تنفيذ البند عبر مثيلين.
        await _unitOfWork.LockRetireeEntitlementsAsync(retireeId);
        var access = await _access.ForPermissionAsync(permission);
        if (!await access.CanEditRetireeAsync(retireeId)) throw new PensionMS.Core.Exceptions.BranchScopeAccessException();
        var item = await _unitOfWork.SettlementItems.Query().Include(i => i.ProcessedRank)
            .FirstOrDefaultAsync(i => i.SettlementItemID == itemId && !i.IsDeleted);
        if (item != null) await _unitOfWork.SettlementItems.ReloadAsync(item);
        var retiree = await access.EditableRetirees().Include(r => r.ApprovalItem)
            .FirstOrDefaultAsync(r => r.RetireeID == retireeId && !r.IsDeleted);
        if (item == null || retiree == null) return ApiResponse<bool>.Fail("التسوية أو المتقاعد غير موجود");
        if (!SettlementExecutionRules.MilitaryNumbersMatch(item.MilitaryNumber, retiree.MilitaryNumber))
            return ApiResponse<bool>.Fail("لا يمكن تنفيذ التسوية: الرقم العسكري لا يطابق المتقاعد");
        if (item.RetireeID.HasValue && item.RetireeID != retireeId)
            return ApiResponse<bool>.Fail("التسوية مرتبطة بمتقاعد آخر");
        var appliedAt = SystemTime.UtcNow;
        var financial = await _financialEntitlementService.ApplySettlementAsync(itemId, retireeId, userId, appliedAt);
        if (!financial.IsSuccess) return ApiResponse<bool>.Fail(financial.Message!);
        if (financial.Data!.IsReplay) return ApiResponse<bool>.Success(true, "التسوية منفذة وأثرها المالي مثبت؛ لم يتغير السجل");

        item.RetireeID = retireeId;
        item.ApprovalItemID = retiree.ApprovalItemID;
        item.FinancialEntitlementID = financial.Data.Entitlement.EntitlementID;
        item.ExecutedAt = appliedAt;
        item.ExecutedByUserID = userId;
        item.UpdatedAt = item.ExecutedAt;
        item.UpdatedByUserID = userId;
        _unitOfWork.SettlementItems.Update(item);
        await _unitOfWork.SaveChangesAsync();
        await _auditService.LogAsync(userId, userId.ToString(), "ExecuteSettlementItem", nameof(SettlementItem),
            item.SettlementItemID, null, System.Text.Json.JsonSerializer.Serialize(new
            { item.RetireeID, item.ProcessedRankID, item.FinancialEntitlementID, item.ExecutedAt }));
        await _notificationService.EnqueueAsync(new CreateNotificationDto
        {
            UserID = userId,
            ActorID = userId,
            Title = "تنفيذ تسوية",
            Message = $"تم تنفيذ تسوية البند رقم {item.SettlementItemID} وحفظ استحقاقها المالي من يوم التنفيذ.",
            Type = "SettlementExecuted",
            Category = NotificationConstants.Categories.Financial,
            Priority = 1
        });
        await _unitOfWork.SaveChangesAsync();
        _cache.Remove("retiree_" + retireeId);
        return ApiResponse<bool>.Success(true, "تم تنفيذ التسوية وحفظ أثرها المالي");
    }

    public async Task<ApiResponse<List<SettlementItemDto>>> GetByRetireeIdAsync(int retireeId)
    {
        var access = await _access.ForCurrentOperationAsync();
        if (!access.Scope.AllBranches) throw new PensionMS.Core.Exceptions.BranchScopeAccessException();
        var result = await _settlementRepository.GetByRetireeIdAsync(retireeId);
        return ApiResponse<List<SettlementItemDto>>.Success(result);
    }

    public async Task<byte[]> ExportDecisionToExcelAsync(int decisionId)
    {
        var access = await _access.ForCurrentOperationAsync();
        if (!access.Scope.AllBranches) throw new PensionMS.Core.Exceptions.BranchScopeAccessException();
        var decision = await _unitOfWork.SettlementDecisions.Query()
            .AsNoTracking()
            .Where(d => d.DecisionID == decisionId && !d.IsDeleted)
            .Select(d => new { d.DecisionNumber, d.DecisionDate, d.DecisionType })
            .FirstOrDefaultAsync();

        var items = await _settlementRepository.GetItemsByDecisionIdAsync(decisionId);

        var title = decision != null
            ? $"قرار تسوية رتب — رقم {decision.DecisionNumber} — {decision.DecisionDate:yyyy/MM/dd}"
            : "قرار تسوية رتب";
        var headers = new[] { "#", "الرقم العسكري", "الاسم الكامل", "الرتبة الحالية", "الرتبة المعالجة", "المعاش المعتمد", "حالة الربط", "ملاحظات" };
        var rows = items.Select((item, index) => new object?[]
        {
            index + 1, item.MilitaryNumber, item.FullName,
            item.CurrentRank?.RankName, item.ProcessedRank?.RankName,
            item.ProcessedRank?.BaseSalary ?? 0,
            item.RetireeID.HasValue ? "مطابق" : "غير مطابق", item.Notes
        }).ToArray();
        return _excelExporter.ExportRows("قرار التسوية", headers, rows, new ExcelReportOptions
        {
            Title = title,
            ReportId = decisionId.ToString(),
            HeaderRow = 3,
            FooterGap = 1,
            FooterLabelSpan = 3,
            FooterText = $"الإجمالي: {items.Count} بند",
            FooterValues = new Dictionary<int, decimal> { [6] = items.Sum(item => item.ProcessedRank?.BaseSalary ?? 0) },
            NumberFormats = new Dictionary<int, string> { [6] = "#,##0" }
        });
    }

    public async Task<byte[]> GenerateImportFailuresExcelAsync(IRemoteFile file, int decisionId)
    {
        var access = await _access.ForCurrentOperationAsync();
        if (!access.Scope.AllBranches) throw new PensionMS.Core.Exceptions.BranchScopeAccessException();
        ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
        using var stream = file.OpenReadStream();
        using var package = new ExcelPackage(stream);

        if (package.Workbook.Worksheets.Count == 0)
            return Array.Empty<byte>();

        var worksheet = package.Workbook.Worksheets[0];
        int rowCount = worksheet.Dimension?.Rows ?? 0;

        // Load existing items for this decision to check for duplicates
        var existingMilNums = new HashSet<string>(
            await _unitOfWork.SettlementItems.Query()
                .AsNoTracking()
                .Where(i => i.DecisionID == decisionId && !i.IsDeleted && !string.IsNullOrEmpty(i.MilitaryNumber))
                .Select(i => i.MilitaryNumber!)
                .ToListAsync(),
            StringComparer.OrdinalIgnoreCase
        );

        // Load all ranks for matching
        var rankList = await _unitOfWork.Ranks.Query().AsNoTracking().ToListAsync();
        var ranks = rankList
            .Select(r => new { Normalized = NormalizeText(r.RankName), Rank = r })
            .Where(x => x.Normalized != null)
            .ToDictionary(x => x.Normalized!, x => x.Rank, StringComparer.OrdinalIgnoreCase);

        var headers = new[] { "رقم الصف", "الرقم العسكري", "الرتبة الحالية", "الاسم الكامل", "الرتبة المعالجة", "سبب الفشل" };
        var rows = new List<object?[]>();
        var processedInFile = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int row = 2; row <= rowCount; row++)
        {
            try
            {
                var militaryNumber = StringHelpers.NormalizeDigits(worksheet.Cells[row, 2].Value?.ToString());
                if (string.IsNullOrWhiteSpace(militaryNumber)) continue;

                // Skip if already in database (request of the user: exclude from report)
                if (existingMilNums.Contains(militaryNumber)) continue;

                // Skip if duplicate within the same file being checked
                if (processedInFile.Contains(militaryNumber)) continue;
                processedInFile.Add(militaryNumber);

                var currentRankName = worksheet.Cells[row, 3].Value?.ToString()?.Trim();
                var fullName = worksheet.Cells[row, 4].Value?.ToString()?.Trim() ?? "";
                var processedRankName = worksheet.Cells[row, 5].Value?.ToString()?.Trim();

                var normalizedCurrent = NormalizeText(currentRankName);
                var normalizedProcessed = NormalizeText(processedRankName);
                ranks.TryGetValue(normalizedCurrent ?? "", out var currentRank);
                ranks.TryGetValue(normalizedProcessed ?? "", out var processedRank);

                if (currentRank == null || processedRank == null)
                {
                    var reason = (currentRank == null ? $"رتبة حالية غير معروفة ({currentRankName})" : "") +
                                 (currentRank == null && processedRank == null ? " | " : "") +
                                 (processedRank == null ? $"رتبة معالجة غير معروفة ({processedRankName})" : "");

                    rows.Add(new object?[] { row, militaryNumber, currentRankName, fullName, processedRankName, reason });
                }
            }
            catch (Exception ex)
            {
                rows.Add(new object?[] { row, null, null, null, null, $"خطأ تقني: {ex.Message}" });
            }
        }

        return _excelExporter.ExportRows("صفوف فاشلة", headers, rows,
            new ExcelReportOptions { IncludeFooter = false, ReportId = decisionId.ToString() });
    }

    public async Task<byte[]> ExportBatchFailureReportAsync(int decisionId)
    {
        var access = await _access.ForCurrentOperationAsync();
        if (!access.Scope.AllBranches) throw new PensionMS.Core.Exceptions.BranchScopeAccessException();
        // Resolve batch ID from decision items
        var batchId = await _unitOfWork.SettlementItems.Query()
            .AsNoTracking()
            .Where(i => i.DecisionID == decisionId)
            .Select(i => i.BatchID)
            .FirstOrDefaultAsync();

        if (batchId == 0)
        {
            var decision = await _unitOfWork.SettlementDecisions.GetByIdAsync(decisionId);
            if (decision != null)
            {
                batchId = await _unitOfWork.SettlementsBatches.Query()
                    .AsNoTracking()
                    .Where(b => !b.IsDeleted && b.BatchNumber.StartsWith(decision.DecisionNumber))
                    .Select(b => b.BatchID)
                    .FirstOrDefaultAsync();
            }
        }

        if (batchId == 0) return Array.Empty<byte>();

        var batch = await _unitOfWork.SettlementsBatches.Query()
            .AsNoTracking()
            .Where(b => b.BatchID == batchId)
            .Select(b => new { b.FailureReportJson, b.BatchNumber })
            .FirstOrDefaultAsync();

        if (batch == null || string.IsNullOrEmpty(batch.FailureReportJson))
            return Array.Empty<byte>();

        var failures = System.Text.Json.JsonSerializer.Deserialize<List<FailureReportItem>>(batch.FailureReportJson);
        if (failures == null) return Array.Empty<byte>();

        var headers = new[] { "رقم الصف", "الرقم العسكري", "الاسم الكامل", "الرتبة الحالية", "الرتبة المعالجة", "سبب الفشل" };
        var rows = failures.Select(f => new object?[]
            { f.Row, f.MilNum, f.Name, f.CurRank, f.ProcRank, f.Reason }).ToArray();
        return _excelExporter.ExportRows("صفوف فاشلة", headers, rows,
            new ExcelReportOptions { IncludeFooter = false, ReportId = decisionId.ToString() });
    }

    // ═══════════════════════════════════════════════════════
    // دوال خاصة مُحسَّنة (Helpers)
    // ═══════════════════════════════════════════════════════

    /// <summary>
    /// هلCASE الكشف مغلق مالياً ومحاسبياً؟ يعتمد BatchStatusConstants.IsApproved، ويفحص
    /// Completed صراحة لأنها ليست ضمن IsApproved (Completed = "مكتمل/معتمد").
    /// </summary>
    private static bool IsBatchFinanciallyLocked(string? status) =>
        BatchStatusConstants.IsApproved(status)
        || status == BatchStatusConstants.Completed;

    /// <summary>
    /// إعادة اشتقاق إجماليات الكشف من البنود غير المحذوفة — مصدر الحقيقة الوحيد.
    /// يمنع الانحراف عن تطبيق += أو -= (إعادة محاولة استيراد، حذف بند، حذف كشف).
    /// </summary>
    private async Task RecalculateBatchTotalsAsync(SettlementsBatch batch)
    {
        var items = _unitOfWork.SettlementItems.Query()
            .AsNoTracking()
            .Where(i => i.BatchID == batch.BatchID);

        batch.TotalCount = await items.CountAsync();

        batch.TotalAmount = await items
            .SumAsync(i => (decimal?)i.ProcessedRank!.BaseSalary) ?? 0m;

        _unitOfWork.SettlementsBatches.Update(batch);
    }

    private static string? NormalizeText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var normalized = text.Trim();
        var diacritics = new[] { '\u064B', '\u064C', '\u064D', '\u064E', '\u064F', '\u0650', '\u0651', '\u0652', '\u0670' };
        foreach (var d in diacritics) normalized = normalized.Replace(d.ToString(), "");
        normalized = normalized.Replace("أ", "ا").Replace("إ", "ا").Replace("آ", "ا");
        normalized = normalized.Replace("ة", "ه");
        return normalized;
    }
}
