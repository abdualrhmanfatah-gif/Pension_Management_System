using PensionMS.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.Extensions.Logging;
using OfficeOpenXml;
using PensionMS.Infrastructure.Reporting.Exporters;
using PensionMS.Core.Constants;
using PensionMS.Core.Rules.Payroll;
using PensionMS.Core.DTOs.Accounting;
using PensionMS.Core.DTOs.Common;
using PensionMS.Core.DTOs.Notifications;
using PensionMS.Core.DTOs.Salary;
using PensionMS.Core.Entities;
using PensionMS.Core.Interfaces;
using PensionMS.Core.Interfaces.Accounting;

namespace PensionMS.Infrastructure.Services.Payroll;

public class SalaryPaymentBatchService : ISalaryPaymentBatchService
{
    // Persistence protection also covers direct DbContext writes. The persistence adapter
    // has already locked all affected files; these operations never save or commit.
    internal static List<EntityEntry<SalaryPaymentItem>> CapturePaymentChanges(PensionDbContext db) =>
        db.ChangeTracker.Entries<SalaryPaymentItem>()
            .Where(e => e.State == EntityState.Added && (e.Entity.StatusID == TransactionStatusConstants.Sent ||
                e.Entity.StatusID == TransactionStatusConstants.Received || e.Entity.SendDate.HasValue) ||
                e.State == EntityState.Modified && e.Properties.Any(p => p.IsModified &&
                    (p.Metadata.Name is nameof(SalaryPaymentItem.StatusID) or nameof(SalaryPaymentItem.Amount) or
                        nameof(SalaryPaymentItem.RecipientID) or nameof(SalaryPaymentItem.SendDate) or
                        nameof(SalaryPaymentItem.ReceiveDate) or nameof(SalaryPaymentItem.IsDeleted)) &&
                    !Equals(p.OriginalValue, p.CurrentValue))).ToList();

    internal static void ValidatePaymentChanges(PensionDbContext db,
        IEnumerable<EntityEntry<SalaryPaymentItem>> payments, ICollection<int> changedFiles)
    {
        foreach (var payment in payments)
        {
            if (!ValidatePaymentMutation(payment)) continue;
            EnsurePaymentAllowed(ActivePaymentFiles(db, payment.Entity.FileID).Any(),
                ActivePaymentHolds(db, payment.Entity.FileID).Any(),
                HasPendingPaymentHold(db, payment.Entity.FileID), changedFiles.Contains(payment.Entity.FileID));
        }
    }

    internal static async Task ValidatePaymentChangesAsync(PensionDbContext db,
        IEnumerable<EntityEntry<SalaryPaymentItem>> payments, ICollection<int> changedFiles, CancellationToken cancellationToken)
    {
        foreach (var payment in payments)
        {
            if (!ValidatePaymentMutation(payment)) continue;
            EnsurePaymentAllowed(await ActivePaymentFiles(db, payment.Entity.FileID).AnyAsync(cancellationToken),
                await ActivePaymentHolds(db, payment.Entity.FileID).AnyAsync(cancellationToken),
                HasPendingPaymentHold(db, payment.Entity.FileID), changedFiles.Contains(payment.Entity.FileID));
        }
    }

    private static bool ValidatePaymentMutation(EntityEntry<SalaryPaymentItem> payment)
    {
        var failure = PensionPaymentStatusRules.EvaluateMutation(payment.State == EntityState.Modified,
            payment.Property(i => i.StatusID).OriginalValue, payment.Entity.StatusID,
            payment.Property(i => i.Amount).OriginalValue, payment.Entity.Amount,
            payment.Property(i => i.RecipientID).OriginalValue, payment.Entity.RecipientID);
        var error = failure switch
        {
            PensionPaymentStatusRules.MutationFailure.AlreadyReceived => "لا يمكن تغيير بند معاش سبق استلامه",
            PensionPaymentStatusRules.MutationFailure.InvalidTransition => "انتقال حالة الحوالة غير مسموح؛ لا يجوز إعادة إرسال بند سبق صرفه أو إلغاؤه",
            PensionPaymentStatusRules.MutationFailure.SentAmountOrRecipientChanged => "لا يمكن تغيير مبلغ أو مستلم بند سبق إرساله",
            _ => null
        };
        if (error != null) throw new InvalidOperationException(error);
        return payment.Entity.StatusID is TransactionStatusConstants.Sent or TransactionStatusConstants.Received ||
            payment.Property(i => i.SendDate).IsModified && payment.Entity.SendDate.HasValue;
    }

    private static IQueryable<RetirementFile> ActivePaymentFiles(PensionDbContext db, int fileId) =>
        db.RetirementFiles.AsNoTracking().Where(f => f.FileID == fileId &&
            f.StatusID == FileStatusConstants.Active && f.ReviewStatus == FileReviewStatus.Approved);

    private static IQueryable<PensionSuspension> ActivePaymentHolds(PensionDbContext db, int fileId) =>
        db.PensionSuspensions.Where(s => s.FileID == fileId && !s.IsDeleted &&
            (s.Status == SuspensionStatusConstants.Active || s.Status == SuspensionStatusConstants.CodeActive));

    private static bool HasPendingPaymentHold(PensionDbContext db, int fileId) =>
        db.ChangeTracker.Entries<PensionSuspension>().Any(e =>
            (e.State == EntityState.Added || e.State == EntityState.Modified) && e.Entity.FileID == fileId && !e.Entity.IsDeleted &&
            (e.Entity.Status == SuspensionStatusConstants.Active || e.Entity.Status == SuspensionStatusConstants.CodeActive));

    private static void EnsurePaymentAllowed(bool active, bool held, bool pendingHold, bool hasFileChanges)
    {
        if (!active || held || pendingHold || hasFileChanges)
            throw new InvalidOperationException("صرف المعاش موقوف حتى اعتماد المراجعة وزوال جميع الإيقافات");
    }

    private readonly IUnitOfWork _unitOfWork;
    private readonly IAccessiblePensionRepository _access;
    private readonly IPensionSuspensionService _pensionSuspensionService;
    private readonly IPayrollGenerationService _payrollGenerationService;
    private readonly IWorkflowTaskService _workflowEngine;
    private readonly INotificationService _notificationService;
    private readonly IJournalEntryService _journalEntry;
    private readonly ILogger<SalaryPaymentBatchService> _logger;
    private readonly ExcelReportExporter _excelExporter;

    public SalaryPaymentBatchService(
        IUnitOfWork unitOfWork,
        IPayrollGenerationService payrollGenerationService,
        IWorkflowTaskService workflowEngine,
        INotificationService notificationService,
        IJournalEntryService journalEntry,
        ILogger<SalaryPaymentBatchService> logger,
        ExcelReportExporter excelExporter, IAccessiblePensionRepository access, IPensionSuspensionService pensionSuspensionService)
    {
        _access = access;
        _pensionSuspensionService = pensionSuspensionService;
        _unitOfWork = unitOfWork;
        _payrollGenerationService = payrollGenerationService;
        _workflowEngine = workflowEngine;
        _notificationService = notificationService;
        _journalEntry = journalEntry;
        _logger = logger;
        _excelExporter = excelExporter;
    }

    // â•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گ
    // BATCH CRUD
    // â•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گ

    public async Task<ApiResponse<PagedResult<SalaryBatchListDto>>> GetAllAsync(
        int page, int pageSize, string? status = null)
    {
        var queries = await _access.ForCurrentOperationAsync();
        var fileIds = queries.FileIds();
        var restricted = !queries.Scope.AllBranches;
        var query = queries.Query(_unitOfWork.SalaryPaymentBatches)
            .AsNoTracking()
            .Where(b => !b.IsDeleted);

        if (!string.IsNullOrWhiteSpace(status))
            query = query.Where(b => b.Status == status);

        var total = await query.CountAsync();
        var items = await query
            .OrderByDescending(b => b.BatchMonth)
            .ThenByDescending(b => b.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(b => new SalaryBatchListDto
            {
                BatchID = b.BatchID,
                BankName = b.Bank.BankName,
                BatchNumber = b.BatchNumber,
                BatchMonth = b.BatchMonth,
                TotalCount = restricted ? b.SalaryPaymentItems.Count(i => !i.IsDeleted && fileIds.Contains(i.FileID)) : b.TotalCount,
                TotalAmount = restricted ? b.SalaryPaymentItems.Where(i => !i.IsDeleted && fileIds.Contains(i.FileID)).Sum(i => (decimal?)i.Amount) ?? 0m : b.TotalAmount,
                Status = b.Status,
                CreatedAt = b.CreatedAt
            })
            .ToListAsync();

        return ApiResponse<PagedResult<SalaryBatchListDto>>.Success(new PagedResult<SalaryBatchListDto>
        {
            Items = items, TotalCount = total, Page = page, PageSize = pageSize
        });
    }

    public async Task<ApiResponse<SalaryBatchDto>> GetByIdAsync(int id)
    {
        var queries = await _access.ForCurrentOperationAsync();
        var batch = await queries.Query(_unitOfWork.SalaryPaymentBatches)
            .AsNoTracking()
            .Include(b => b.Bank)
            .Include(b => b.ImportedByUser)
            .Include(b => b.ApprovedByUser)
            .FirstOrDefaultAsync(b => b.BatchID == id && !b.IsDeleted);

        if (batch == null)
            return ApiResponse<SalaryBatchDto>.Fail("كشف الصرف غير موجود");

        var result = MapToDto(batch);
        if (!queries.Scope.AllBranches)
        {
            var items = queries.Query(_unitOfWork.SalaryPaymentItems).Where(i => i.BatchID == id && !i.IsDeleted);
            result.TotalCount = await items.CountAsync();
            result.TotalAmount = await items.SumAsync(i => (decimal?)i.Amount) ?? 0m;
        }
        return ApiResponse<SalaryBatchDto>.Success(result);
    }

    public async Task<ApiResponse<SalaryBatchDto>> CreateAsync(CreateSalaryBatchDto dto, int userId)
    {
        var queries = await _access.ForCurrentOperationAsync();
        if (!queries.Scope.AllBranches) throw new PensionMS.Core.Exceptions.BranchScopeAccessException();
        // Validate bank
        var bank = await _unitOfWork.Banks.GetByIdAsync(dto.BankID);
        if (bank == null)
            return ApiResponse<SalaryBatchDto>.Fail("البنك غير موجود");

        var batch = new SalaryPaymentBatch
        {
            BankID = dto.BankID,
            BatchMonth = dto.BatchMonth,
            BatchNumber = dto.BatchNumber,
            ImportedByUserID = userId,
            ReceivedDate = SystemTime.UtcNow,
            Status = BatchStatusConstants.Draft,
            Notes = dto.Notes,
            TotalCount = 0,
            TotalAmount = 0,
            CreatedAt = SystemTime.UtcNow
        };

        await _unitOfWork.SalaryPaymentBatches.AddAsync(batch);
        await _unitOfWork.SaveChangesAsync();

        await _workflowEngine.CreateSalaryBatchApprovalTaskAsync(batch.BatchID, batch.BatchMonth);

        try
        {
            await _notificationService.NotifyRoleAsync("Accountant", new CreateNotificationDto
            {
                UserID = 0,
                Title = "كشف صرف جديد",
                Message = $"تم إنشاء كشف صرف جديد رقم ({batch.BatchNumber}) لشهر {batch.BatchMonth:yyyy/MM} بانتظار الاعتماد.",
                Type = NotificationConstants.Types.Info,
                Category = NotificationConstants.Categories.Financial,
                Priority = NotificationConstants.Priorities.Normal,
                ActorID = userId,
                RelatedTableID = SystemTableConstants.SalaryPaymentBatches,
                RelatedRecordID = batch.BatchID
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "فشل إرسال إشعار إنشاء كشف الصرف {BatchId}", batch.BatchID);
        }

        // Reload for DTO
        var created = await queries.Query(_unitOfWork.SalaryPaymentBatches)
            .Include(b => b.Bank)
            .Include(b => b.ImportedByUser)
            .FirstAsync(b => b.BatchID == batch.BatchID);

        return ApiResponse<SalaryBatchDto>.Success(MapToDto(created), "تم إنشاء كشف الصرف بنجاح");
    }

    public Task<ApiResponse<bool>> ApproveAsync(int batchId, int userId) =>
        UnitOfWorkTransaction.ExecuteAsync(_unitOfWork, () => ApproveCoreAsync(batchId, userId));

    private async Task<ApiResponse<bool>> ApproveCoreAsync(int batchId, int userId)
    {
        var queries = await _access.ForCurrentOperationAsync();
        await _unitOfWork.LockSalaryBatchAsync(batchId);
        var batch = await queries.Query(_unitOfWork.SalaryPaymentBatches).FirstOrDefaultAsync(e => e.BatchID == batchId);
        if (batch != null) await _unitOfWork.SalaryPaymentBatches.ReloadAsync(batch);
        if (batch == null || batch.IsDeleted)
            return ApiResponse<bool>.Fail("كشف الصرف غير موجود");

        if (!BatchStatusConstants.IsDraft(batch.Status))
            return ApiResponse<bool>.Fail("لا يمكن اعتماد كشف غير مسودة");

        await _unitOfWork.LockPayrollPeriodAsync(batch.BatchMonth);

        if (batch.TotalCount == 0)
            return ApiResponse<bool>.Fail("لا يمكن اعتماد كشف فارغ");

        var savedItems = await queries.Query(_unitOfWork.SalaryPaymentItems).AsNoTracking()
            .Where(i => i.BatchID == batchId && !i.IsDeleted).ToListAsync();
        var savedFileIds = savedItems.Select(i => i.FileID).Distinct().OrderBy(id => id).ToArray();
        foreach (var fileId in savedFileIds) await _unitOfWork.LockFileReviewAsync(fileId);
        if (await queries.Query(_unitOfWork.RetirementFiles).AnyAsync(f => savedFileIds.Contains(f.FileID) &&
            f.StatusID == FileStatusConstants.Pending && f.PreviousStatusID == FileStatusConstants.New))
            return ApiResponse<bool>.Fail("يتضمن الكشف ملفًا لم يعتمد للمرة الأولى؛ أعد توليد الكشف لاستبعاد الملفات غير المعتمدة");
        var current = await _payrollGenerationService.GenerateForBatchAsync(batch, SystemTime.UtcNow, userId);
        var currentItems = current.GeneratedItems.Where(i => savedFileIds.Contains(i.FileID)).ToList();
        if (savedItems.Count == 0 || savedItems.Count != currentItems.Count || savedItems.Any(old =>
            !currentItems.Any(item => item.FileID == old.FileID && item.RecipientID == old.RecipientID &&
                item.Amount == old.Amount && item.PaymentBookID == old.PaymentBookID)))
            return ApiResponse<bool>.Fail("تغيرت أهلية الملف أو حصصه أو مستلموه؛ أعد توليد الكشف قبل الاعتماد");



        batch.Status = BatchStatusConstants.Approved;
        batch.ApprovedByUserID = userId;
        batch.ApprovedAt = SystemTime.UtcNow;

        // Accounting: pension disbursement entry
        var periodId = await _journalEntry.GetPeriodIdForDateAsync(batch.ApprovedAt.Value);
        var accResult = await _journalEntry.CreateIntegrationEntryAsync(new FinancialOperationRequestDto
        {
            OperationType = FinancialOperationType.PensionDisbursement,
            Amount = batch.TotalAmount,
            PeriodID = periodId,
            OperationDate = batch.ApprovedAt.Value,
            Description = $"صرف معاشات تقاعدية — كشف رقم {batch.BatchNumber} — شهر {batch.BatchMonth:yyyy/MM}",
            SourceReferenceID = batch.BatchID
        }, userId);

        if (!accResult.IsSuccess)
        {
            return ApiResponse<bool>.Fail(accResult.Message);
        }

        await _unitOfWork.SaveChangesAsync();

        await _workflowEngine.ResolveSalaryBatchApprovalTasksAsync(batchId, userId);

        await _notificationService.EnqueueRoleAsync("Accountant", new CreateNotificationDto
        {
            Title = "اعتماد كشف صرف",
            Message = $"تم اعتماد كشف صرف المعاشات رقم ({batch.BatchNumber}) لشهر {batch.BatchMonth:yyyy/MM} بنجاح وهو جاهز للصرف.",
            Type = NotificationConstants.Types.Success,
            Category = NotificationConstants.Categories.Financial,
            Priority = NotificationConstants.Priorities.High,
            ActorID = userId,
            RelatedTableID = SystemTableConstants.SalaryPaymentBatches,
                RelatedRecordID = batch.BatchID
        });
        await _unitOfWork.SaveChangesAsync();
        return ApiResponse<bool>.Success(true, "تم اعتماد كشف الصرف");
    }

    public async Task<ApiResponse<bool>> DeleteAsync(int batchId, int userId)
    {
        var queries = await _access.ForCurrentOperationAsync();
        var batch = await queries.Query(_unitOfWork.SalaryPaymentBatches).FirstOrDefaultAsync(e => e.BatchID == batchId);
        if (batch == null || batch.IsDeleted)
            return ApiResponse<bool>.Fail("كشف الصرف غير موجود");

        if (!BatchStatusConstants.IsDraft(batch.Status))
            return ApiResponse<bool>.Fail("لا يمكن حذف كشف معتمد");

        batch.IsDeleted = true;
        batch.DeletedAt = SystemTime.UtcNow;
        batch.DeletedByUserID = userId;
        await _unitOfWork.SaveChangesAsync();

        return ApiResponse<bool>.Success(true, "تم حذف كشف الصرف");
    }

    // â•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گ
    // ITEM GENERATION â€” ط§ظ„ظ…ظ†ط·ظ‚ ط§ظ„ط£ط³ط§ط³ظٹ
    // â•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گ

    public async Task<ApiResponse<GenerateItemsResultDto>> GenerateItemsAsync(int batchId, int userId)
    {
        var queries = await _access.ForCurrentOperationAsync();
        if (!queries.Scope.AllBranches) throw new PensionMS.Core.Exceptions.BranchScopeAccessException();
        var ownsTransaction = !_unitOfWork.HasActiveTransaction;
        if (ownsTransaction) await _unitOfWork.BeginTransactionAsync();
        try
        {
            await _unitOfWork.LockSalaryBatchAsync(batchId);
            var batch = await queries.Query(_unitOfWork.SalaryPaymentBatches).FirstOrDefaultAsync(e => e.BatchID == batchId);
            if (batch != null) await _unitOfWork.SalaryPaymentBatches.ReloadAsync(batch);
            if (batch == null || batch.IsDeleted || !BatchStatusConstants.IsDraft(batch.Status))
            {
                if (ownsTransaction) await _unitOfWork.RollbackAsync();
                return ApiResponse<GenerateItemsResultDto>.Fail(batch == null || batch.IsDeleted
                    ? "كشف الصرف غير موجود" : "لا يمكن توليد عناصر لكشف معتمد");
            }

            var now = SystemTime.UtcNow;
            await _unitOfWork.LockPayrollPeriodAsync(batch.BatchMonth);
            var genResult = await _payrollGenerationService.GenerateForBatchAsync(batch, now, userId);
            var existingItems = await queries.Query(_unitOfWork.SalaryPaymentItems)
                .Where(i => i.BatchID == batchId && !i.IsDeleted).ToListAsync();
            foreach (var item in existingItems)
            {
                item.IsDeleted = true;
                item.DeletedAt = now;
                item.DeletedByUserID = userId;
            }
            foreach (var item in genResult.GeneratedItems)
                await _unitOfWork.SalaryPaymentItems.AddAsync(item);

            batch.TotalCount = genResult.GeneratedItems.Count;
            batch.TotalAmount = genResult.GeneratedItems.Sum(i => i.Amount);
            await _notificationService.EnqueueRoleAsync("Manager", new CreateNotificationDto
            {
                Title = "اكتمال توليد الرواتب",
                Message = $"تم توليد {batch.TotalCount} عنصر صرف بإجمالي {batch.TotalAmount:N2} ريال.",
                Type = NotificationConstants.Types.Success,
                Category = NotificationConstants.Categories.Financial,
                Priority = NotificationConstants.Priorities.High,
                ActorID = userId,
                RelatedTableID = SystemTableConstants.SalaryPaymentBatches,
                RelatedRecordID = batch.BatchID
            });
            await _unitOfWork.SaveChangesAsync();
            if (ownsTransaction) await _unitOfWork.CommitAsync();

            var result = new GenerateItemsResultDto
            {
                GeneratedCount = genResult.GeneratedItems.Count,
                SkippedCount = genResult.SkippedItems.Count,
                TotalAmount = batch.TotalAmount,
                SkippedItems = genResult.SkippedItems
            };
            return ApiResponse<GenerateItemsResultDto>.Success(result,
                $"تم توليد {result.GeneratedCount} عنصر صرف بإجمالي {result.TotalAmount:N0}");
        }
        catch
        {
            if (ownsTransaction) await _unitOfWork.RollbackAsync();
            throw;
        }
    }

    // â•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گ
    // ITEMS
    // â•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گ

    public async Task<ApiResponse<List<SalaryPaymentItemDto>>> GetItemsByBatchIdAsync(int batchId)
    {
        var queries = await _access.ForCurrentOperationAsync();
        var items = await queries.Query(_unitOfWork.SalaryPaymentItems)
            .AsNoTracking()
            .Where(i => i.BatchID == batchId && !i.IsDeleted)
            .Include(i => i.Retiree)
            .Include(i => i.RetirementFile)
                .ThenInclude(f => f.PensionSuspensions)
            .Include(i => i.Status)
            .Include(i => i.PaymentBook)
            .Include(i => i.Recipient)
                .ThenInclude(r => r.Agent).ThenInclude(a => a!.EntitledPerson)
            .Include(i => i.Recipient)
                .ThenInclude(r => r.Guardian)
            .Include(i => i.Recipient)
                .ThenInclude(r => r.EntitledPerson)
            .OrderBy(i => i.RetirementFile.FileNumber)
            .Select(i => MapItemToDto(i))
            .ToListAsync();

        return ApiResponse<List<SalaryPaymentItemDto>>.Success(items);
    }

    public async Task<ApiResponse<List<SalaryPaymentItemDto>>> GetItemsByFileIdAsync(int fileId)
    {
        var queries = await _access.ForCurrentOperationAsync();
        var items = await queries.Query(_unitOfWork.SalaryPaymentItems)
            .AsNoTracking()
            .Where(i => i.FileID == fileId && !i.IsDeleted)
            .Include(i => i.Retiree)
            .Include(i => i.RetirementFile)
                .ThenInclude(f => f.PensionSuspensions)
            .Include(i => i.Status)
            .Include(i => i.Batch)
            .Include(i => i.PaymentBook)
            .Include(i => i.Recipient)
                .ThenInclude(r => r.Agent).ThenInclude(a => a!.EntitledPerson)
            .Include(i => i.Recipient)
                .ThenInclude(r => r.Guardian)
            .Include(i => i.Recipient)
                .ThenInclude(r => r.EntitledPerson)
            .OrderByDescending(i => i.Batch!.BatchMonth)
            .Select(i => MapItemToDto(i))
            .ToListAsync();

        return ApiResponse<List<SalaryPaymentItemDto>>.Success(items);
    }

    public async Task<ApiResponse<bool>> UpdateItemStatusAsync(int itemId, UpdateItemStatusDto dto)
    {
        var queries = await _access.ForCurrentOperationAsync();
        var item = await queries.Query(_unitOfWork.SalaryPaymentItems)
            .Include(i => i.Batch)
            .FirstOrDefaultAsync(i => i.PaymentItemID == itemId);
        if (item == null || item.IsDeleted)
            return ApiResponse<bool>.Fail("عنصر الصرف غير موجود");

        if (item.Batch == null)
            return ApiResponse<bool>.Fail("بيانات الدفعة غير مرتبطة بهذا العنصر");

        if (!BatchStatusConstants.IsApproved(item.Batch.Status))
            return ApiResponse<bool>.Fail("لا يمكن تحديث حالة عنصر الصرف قبل اعتماد كشف الصرف");

        var hold = await _pensionSuspensionService.CheckPaymentHoldAsync(item.FileID);
        if (!hold.IsSuccess) return ApiResponse<bool>.Fail(hold.Message!);
        if (hold.Data!.IsHeld)
            return ApiResponse<bool>.Fail(hold.Data.Reason!);
        var mutation = PensionPaymentStatusRules.EvaluateMutation(true, item.StatusID, dto.StatusID,
            item.Amount, item.Amount, item.RecipientID, item.RecipientID);
        if (mutation == PensionPaymentStatusRules.MutationFailure.AlreadyReceived)
            return ApiResponse<bool>.Fail("لا يمكن تغيير بند سبق استلامه");
        if (mutation == PensionPaymentStatusRules.MutationFailure.InvalidTransition)
            return ApiResponse<bool>.Fail("انتقال حالة الحوالة غير مسموح");
        item.StatusID = dto.StatusID;
        if (dto.TransactionNumber != null) item.TransactionNumber = dto.TransactionNumber;
        if (dto.SendDate.HasValue) item.SendDate = dto.SendDate;
        if (dto.ReceiveDate.HasValue) item.ReceiveDate = dto.ReceiveDate;
        if (dto.FailureReason != null) item.FailureReason = dto.FailureReason;

        await _unitOfWork.SaveChangesAsync();

        return ApiResponse<bool>.Success(true, "تم تحديث حالة عنصر الصرف");
    }

    // â•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گ
    // EXCEL EXPORT
    // â•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گ

    public async Task<byte[]> ExportBatchToExcelAsync(int batchId)
    {
        var queries = await _access.ForCurrentOperationAsync();
        var batch = await queries.Query(_unitOfWork.SalaryPaymentBatches)
            .AsNoTracking()
            .Include(b => b.Bank)
            .FirstOrDefaultAsync(b => b.BatchID == batchId && !b.IsDeleted);

        var items = await queries.Query(_unitOfWork.SalaryPaymentItems)
            .AsNoTracking()
            .Where(i => i.BatchID == batchId && !i.IsDeleted &&
                i.StatusID == TransactionStatusConstants.PendingSend && i.RetirementFile.StatusID == FileStatusConstants.Active &&
                i.RetirementFile.ReviewStatus == FileReviewStatus.Approved &&
                !i.RetirementFile.PensionSuspensions.Any(h => !h.IsDeleted &&
                    (h.Status == SuspensionStatusConstants.Active || h.Status == SuspensionStatusConstants.CodeActive)))
            .Include(i => i.Retiree)
            .Include(i => i.RetirementFile)
                .ThenInclude(f => f.PensionSuspensions)
            .Include(i => i.Status)
            .Include(i => i.PaymentBook)
            .Include(i => i.Recipient)                // Snapshot of المستلم
                .ThenInclude(r => r.Agent).ThenInclude(a => a!.EntitledPerson)
            .Include(i => i.Recipient)
                .ThenInclude(r => r.Guardian)
            .Include(i => i.Recipient)
                .ThenInclude(r => r.EntitledPerson)
            .OrderBy(i => i.RetirementFile.FileNumber)
            .ToListAsync();

        // ── Header info ──
        string bankName = batch?.Bank?.BankName ?? "غير محدد";
        DateTime batchMonth = batch?.BatchMonth ?? DateTime.MinValue;
        var title = batch != null
            ? $"كشف صرف المعاشات — {bankName} — {batchMonth:yyyy/MM}"
            : "كشف صرف المعاشات";

        // â”€â”€ Column headers â”€â”€
        var headers = new[] {
            "#",
            "رقم الملف",
            "اسم المتقاعد",
            "اسم المستلم",
            "الرقم الوطني للمستلم",
            "هاتف المستلم",
            "المبلغ",
            "الحالة",
            "رقم الحوالة",
            "تاريخ الإرسال",
            "تاريخ الاستلام",
            "الفرع المرسل",
            "الفرع المستلم",
            "العملة",
            "المرسل",
            "حالة المعاش",
            "دفتر الصرف",
            "نوع المستلم",
            "ملاحظات",
            "معرف بند الصرف"
        };
        var rows = new List<object?[]>(items.Count);

        // â”€â”€ Data rows â”€â”€
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];

            // بيانات المستلم (متقاعد / وكيل / وصي / مستحق)
            var sr = item.Recipient;
            string recipientName;
            string recipientNationalId;
            string recipientPhone;

            if (sr != null && (sr.AgentID.HasValue || sr.Agent != null))
            {
                var a = sr.Agent;
                recipientName = a?.FullName ?? string.Empty;
                recipientNationalId = a?.NationalID ?? string.Empty;
                recipientPhone = a?.Phone ?? string.Empty;
                // إضافة اسم المستحق "عن حساب X"
                if (a?.EntitledID.HasValue == true && a?.EntitledPerson != null)
                    recipientName += $" — عن حساب: {a.EntitledPerson.FullName}";
            }
            else if (sr != null && (sr.GuardianID.HasValue || sr.Guardian != null))
            {
                var g = sr.Guardian;
                recipientName = g?.FullName ?? string.Empty;
                recipientNationalId = g?.NationalID ?? string.Empty;
                recipientPhone = g?.Phone ?? string.Empty;
            }
            else if (sr != null && (sr.EntitledID.HasValue || sr.EntitledPerson != null))
            {
                var e = sr.EntitledPerson;
                recipientName = e?.FullName ?? string.Empty;
                recipientNationalId = e?.NationalID ?? string.Empty;
                recipientPhone = e?.Phone ?? string.Empty;
            }
            else
            {
                // المستلم هو المتقاعد نفسه أو غير محدد
                var r = item.Retiree;
                recipientName = r?.FullName ?? string.Empty;
                recipientNationalId = r?.NationalID ?? string.Empty;
                recipientPhone = r?.Phone ?? string.Empty;
            }

            var hasSuspension = item.RetirementFile?.PensionSuspensions.Any(s => (s.Status == SuspensionStatusConstants.Active || s.Status == SuspensionStatusConstants.CodeActive) && !s.IsDeleted) ?? false;
            rows.Add(new object?[]
            {
                i + 1, item.RetirementFile?.FileNumber, item.Retiree?.FullName,
                recipientName, recipientNationalId, recipientPhone, item.Amount,
                item.Status?.StatusName, item.TransactionNumber,
                item.SendDate?.ToString("yyyy/MM/dd"), item.ReceiveDate?.ToString("yyyy/MM/dd"),
                item.SenderBranch, item.ReceiverBranch, item.Currency, item.Sender,
                hasSuspension ? "موقوف" : "نشط", item.PaymentBook?.BookNumber,
                item.Recipient?.RecipientType, item.FailureReason, item.PaymentItemID
            });
        }

        // â”€â”€ Footer â”€â”€
        return _excelExporter.ExportRows("كشف الصرف", headers, rows, new ExcelReportOptions
        {
            Title = title,
            ReportId = batchId.ToString(),
            HeaderRow = 3,
            FooterGap = 1,
            FooterLabelSpan = 3,
            FooterText = $"الإجمالي: {items.Count} مستفيد",
            FooterValues = new Dictionary<int, decimal> { [7] = items.Sum(item => item.Amount) },
            NumberFormats = new Dictionary<int, string> { [7] = "#,##0" }
        });
    }

    // â•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گ
    // EXCEL IMPORT (Transaction Results)
    // â•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گ

    public async Task<ApiResponse<ImportResultDto>> ImportTransactionResultsAsync(int batchId, Stream excelStream)
    {
        var queries = await _access.ForCurrentOperationAsync();
        if (!queries.Scope.AllBranches) throw new PensionMS.Core.Exceptions.BranchScopeAccessException();
        var batch = await queries.Query(_unitOfWork.SalaryPaymentBatches).FirstOrDefaultAsync(e => e.BatchID == batchId);
        if (batch == null || batch.IsDeleted)
            return ApiResponse<ImportResultDto>.Fail("كشف الصرف غير موجود");

        if (!BatchStatusConstants.IsApproved(batch.Status))
            return ApiResponse<ImportResultDto>.Fail("لا يمكن استيراد نتائج الحوالات إلا بعد اعتماد كشف الصرف");

        var result = new ImportResultDto();

        using var package = new ExcelPackage(excelStream);
        var ws = package.Workbook.Worksheets.FirstOrDefault();
        if (ws == null)
            return ApiResponse<ImportResultDto>.Fail("ملف Excel فارغ");

        // Load all items for this batch
        var batchItems = await queries.Query(_unitOfWork.SalaryPaymentItems)
            .Where(i => i.BatchID == batchId && !i.IsDeleted)
            .Include(i => i.RetirementFile)
            .ToListAsync();

        var statuses = await _unitOfWork.TransactionStatuses.Query()
            .AsNoTracking()
            .ToListAsync();

        // Two supported formats:
        // 1) "تقرير مبسط" للاستيراد: FileNumber | TransactionNumber | StatusName | FailureReason | SendDate | ReceiveDate | SenderBranch | ReceiverBranch | Currency | Sender (from row 2)
        // 2) نفس ملف التصدير من النظام بعد تعبئة الحقول (Export layout):
        //    # | FileNumber | RetireeName | RecipientName | NationalID | Phone | Amount | StatusName | TransactionNumber | SendDate | ReceiveDate | SenderBranch | ReceiverBranch | Currency | Sender | SalaryStatus | BookNumber | RecipientType | FailureReason

        var endRow = ws.Dimension?.End.Row ?? 0;

        // نحاول كشف ما إذا كان الملف هو نسخة من ملف التصدير
        var headerFileNumberExport = ws.Cells[3, 2].Text?.Trim();
        var isExportLayout = headerFileNumberExport == ExportLayoutConstants.FileNumber;

        int startRow = isExportLayout ? 4 : 2;
        var headerRow = isExportLayout ? 3 : 1;
        var itemIdColumn = Enumerable.Range(1, ws.Dimension?.End.Column ?? 1)
            .FirstOrDefault(column => ws.Cells[headerRow, column].Text.Trim() == "معرف بند الصرف");
        var seenItemIds = new HashSet<int>();

        for (int row = startRow; row <= endRow; row++)
        {
            string? fileNumber;
            string? transactionNumber;
            string? statusName;
            string? failureReason;
            string? sendDateText = null;
            string? receiveDateText = null;
            string? senderBranch = null;
            string? receiverBranch = null;
            string? currency = null;
            string? sender = null;

            if (isExportLayout)
            {
                // نفس تنسيق التصدير
                fileNumber = ws.Cells[row, 2].Text?.Trim();   // رقم الملف
                statusName = ws.Cells[row, 8].Text?.Trim();   // الحالة
                transactionNumber = ws.Cells[row, 9].Text?.Trim(); // رقم الحوالة
                sendDateText = ws.Cells[row, 10].Text?.Trim();
                receiveDateText = ws.Cells[row, 11].Text?.Trim();
                senderBranch = ws.Cells[row, 12].Text?.Trim();
                receiverBranch = ws.Cells[row, 13].Text?.Trim();
                currency = ws.Cells[row, 14].Text?.Trim();
                sender = ws.Cells[row, 15].Text?.Trim();
                failureReason = ws.Cells[row, 19].Text?.Trim();    // ملاحظات / سبب الفشل
            }
            else
            {
                // التنسيق المبسط
                fileNumber = ws.Cells[row, 1].Text?.Trim();
                transactionNumber = ws.Cells[row, 2].Text?.Trim();
                statusName = ws.Cells[row, 3].Text?.Trim();
                failureReason = ws.Cells[row, 4].Text?.Trim();
                // Optionally extract from simplified if present but typically simpler
                sendDateText = ws.Cells[row, 5].Text?.Trim();
                receiveDateText = ws.Cells[row, 6].Text?.Trim();
                senderBranch = ws.Cells[row, 7].Text?.Trim();
                receiverBranch = ws.Cells[row, 8].Text?.Trim();
                currency = ws.Cells[row, 9].Text?.Trim();
                sender = ws.Cells[row, 10].Text?.Trim();
            }

            if (string.IsNullOrWhiteSpace(fileNumber)) continue;
            if (fileNumber.StartsWith("الإجمالي")) continue;

            SalaryPaymentItem? item;
            if (itemIdColumn > 0)
            {
                if (!int.TryParse(ws.Cells[row, itemIdColumn].Text.Trim(), out var itemId) || !seenItemIds.Add(itemId))
                {
                    result.Errors.Add($"سطر {row}: معرف بند الصرف مفقود أو مكرر");
                    result.SkippedCount++;
                    continue;
                }
                item = batchItems.SingleOrDefault(i => i.PaymentItemID == itemId && i.RetirementFile?.FileNumber == fileNumber);
            }
            else
            {
                var candidates = batchItems.Where(i => i.RetirementFile?.FileNumber == fileNumber).ToList();
                if (candidates.Count > 1)
                {
                    result.Errors.Add($"سطر {row}: الملف {fileNumber} له عدة مستلمين؛ استخدم ملف التصدير الذي يتضمن معرف بند الصرف");
                    result.SkippedCount++;
                    continue;
                }
                item = candidates.SingleOrDefault();
                if (item != null && !seenItemIds.Add(item.PaymentItemID))
                {
                    result.Errors.Add($"سطر {row}: تكرار بند الصرف");
                    result.SkippedCount++;
                    continue;
                }
            }
            if (item == null || item.RetirementFile == null)
            {
                result.Errors.Add($"سطر {row}: رقم الملف {fileNumber} غير موجود في الكشف");
                result.SkippedCount++;
                continue;
            }

            var hold = await _pensionSuspensionService.CheckPaymentHoldAsync(item.FileID);
            if (!hold.IsSuccess || hold.Data!.IsHeld || item.StatusID == TransactionStatusConstants.Received)
            {
                var reason = !hold.IsSuccess ? hold.Message : hold.Data!.IsHeld
                    ? hold.Data.Reason : "سبق استلام بند الصرف";
                result.Errors.Add($"سطر {row}: {reason}");
                result.SkippedCount++;
                continue;
            }

            // Match status (Fuzzy matching)
            if (!string.IsNullOrWhiteSpace(statusName))
            {
                var normalizedInput = statusName.Replace("إ", "ا").Replace("أ", "ا").Replace("آ", "ا").Replace("ى", "ي").Replace("ة", "ه").Trim();
                var status = statuses.FirstOrDefault(s => 
                    s.StatusName.Replace("إ", "ا").Replace("أ", "ا").Replace("آ", "ا").Replace("ى", "ي").Replace("ة", "ه").Trim() == normalizedInput);
                
                if (status != null)
                {
                    if (!PensionPaymentStatusRules.CanChange(item.StatusID, status.StatusID))
                    {
                        result.Errors.Add($"سطر {row}: انتقال حالة الحوالة غير مسموح");
                        result.SkippedCount++;
                        continue;
                    }
                    item.StatusID = status.StatusID;
                }
                else
                {
                    result.Errors.Add($"سطر {row}: حالة غير معروفة '{statusName}' للملف {fileNumber}");
                }
            }

            if (!string.IsNullOrWhiteSpace(transactionNumber))
                item.TransactionNumber = transactionNumber;

            if (!string.IsNullOrWhiteSpace(failureReason))
                item.FailureReason = failureReason;

            if (!string.IsNullOrWhiteSpace(senderBranch)) item.SenderBranch = senderBranch;
            if (!string.IsNullOrWhiteSpace(receiverBranch)) item.ReceiverBranch = receiverBranch;
            if (!string.IsNullOrWhiteSpace(currency)) item.Currency = currency;
            if (!string.IsNullOrWhiteSpace(sender)) item.Sender = sender;

            if (DateTime.TryParse(sendDateText, out var sDate)) item.SendDate = sDate;
            if (DateTime.TryParse(receiveDateText, out var rDate)) item.ReceiveDate = rDate;

            result.UpdatedCount++;
        }

        await _unitOfWork.SaveChangesAsync();

        return ApiResponse<ImportResultDto>.Success(result,
            $"تم تحديث {result.UpdatedCount} عنصر — {result.SkippedCount} مستبعد");
    }

    // â•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گ
    // MAPPING
    // â•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گâ•گ

    private static SalaryBatchDto MapToDto(SalaryPaymentBatch b) => new()
    {
        BatchID = b.BatchID,
        BankID = b.BankID,
        BankName = b.Bank?.BankName,
        BatchNumber = b.BatchNumber,
        BatchMonth = b.BatchMonth,
        ReceivedDate = b.ReceivedDate,
        TotalCount = b.TotalCount,
        TotalAmount = b.TotalAmount,
        Status = b.Status,
        ApprovedAt = b.ApprovedAt,
        ApprovedByUserName = b.ApprovedByUser?.FullName,
        ImportedByUserName = b.ImportedByUser?.FullName,
        Notes = b.Notes,
        CreatedAt = b.CreatedAt
    };

    private static SalaryPaymentItemDto MapItemToDto(SalaryPaymentItem i)
    {
        // تحديد نوع المستلم اعتماداً على مفاتيح الربط (وليس النص المخزن)
        string recipientType;
        string recipientName;

        if (i.Recipient != null && (i.Recipient.AgentID.HasValue || i.Recipient.Agent != null))
        {
            recipientType = "Agent";
            recipientName = i.Recipient.Agent?.FullName ?? string.Empty;
        }
        else if (i.Recipient != null && (i.Recipient.GuardianID.HasValue || i.Recipient.Guardian != null))
        {
            recipientType = "Guardian";
            recipientName = i.Recipient.Guardian?.FullName ?? string.Empty;
        }
        else if (i.Recipient != null && (i.Recipient.EntitledID.HasValue || i.Recipient.EntitledPerson != null))
        {
            recipientType = "EntitledPerson";
            recipientName = i.Recipient.EntitledPerson?.FullName ?? string.Empty;
        }
        else
        {
            recipientType = "Retiree";
            recipientName = i.Retiree?.FullName ?? string.Empty;
        }

        return new SalaryPaymentItemDto
        {
            PaymentItemID = i.PaymentItemID,
            BatchID = i.BatchID,
            RetireeFullName = i.Retiree?.FullName,
            FileNumber = i.RetirementFile?.FileNumber,
            Amount = i.Amount,
            StatusName = i.Status?.StatusName,
            PaymentBookNumber = i.PaymentBook?.BookNumber,
            RecipientName = recipientName,
            RecipientType = recipientType,
            TransactionNumber = i.TransactionNumber,
            SendDate = i.SendDate,
            ReceiveDate = i.ReceiveDate,
            FailureReason = i.FailureReason,
            SenderBranch = i.SenderBranch,
            ReceiverBranch = i.ReceiverBranch,
            Currency = i.Currency,
            Sender = i.Sender,
            SalaryStatus = PensionSalaryStatusRules.Describe(i.RetirementFile?.StatusID,
                i.RetirementFile?.ReviewStatus ?? FileReviewStatus.None,
                i.RetirementFile?.PensionSuspensions.Any(s => !s.IsDeleted &&
                    (s.Status == SuspensionStatusConstants.Active || s.Status == SuspensionStatusConstants.CodeActive)) ?? false)
        };
    }
}
