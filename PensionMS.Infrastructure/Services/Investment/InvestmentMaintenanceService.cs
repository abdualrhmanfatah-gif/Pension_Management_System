using Microsoft.EntityFrameworkCore;
using PensionMS.Core.DTOs.Common;
using PensionMS.Core.DTOs.Investment;
using PensionMS.Core.Entities.Investment;
using PensionMS.Core.Interfaces;
using PensionMS.Core.Constants;

namespace PensionMS.Infrastructure.Services.Investment;

public class InvestmentMaintenanceService : IInvestmentMaintenanceService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IAccessiblePensionRepository _access;

    public InvestmentMaintenanceService(IUnitOfWork unitOfWork, IAccessiblePensionRepository access)
    {
        _unitOfWork = unitOfWork;
        _access = access;
    }

    // ----------------------------------------------------------------------
    // MAINTENANCE REQUESTS
    // ----------------------------------------------------------------------

    public async Task<ApiResponse<int>> CreateMaintenanceRequestAsync(CreateMaintenanceRequestDto dto, int userId)
    {
        var queries = await _access.ForCurrentOperationAsync();
        var property = await queries.Query(_unitOfWork.InvestmentProperties)
            .FirstOrDefaultAsync(p => p.PropertyID == dto.PropertyID && !p.IsDeleted);
        if (property == null || property.IsDeleted)
            return ApiResponse<int>.Fail("العقار غير موجود");

        if (dto.UnitID.HasValue)
        {
            var unit = await queries.Query(_unitOfWork.PropertyUnits)
                .FirstOrDefaultAsync(u => u.UnitID == dto.UnitID.Value && u.PropertyID == dto.PropertyID && !u.IsDeleted);
            if (unit == null || unit.IsDeleted)
                return ApiResponse<int>.Fail("الوحدة غير موجودة");
        }

        if (dto.TenantID.HasValue)
        {
            if (!await ReferenceableTenants(queries).AnyAsync(t => t.TenantID == dto.TenantID.Value))
                return ApiResponse<int>.Fail("المستأجر غير موجود");
        }

        var request = new MaintenanceRequest
        {
            PropertyID = dto.PropertyID,
            UnitID = dto.UnitID,
            TenantID = dto.TenantID,
            Priority = dto.Priority,
            Description = dto.Description,
            DamagePhotosJson = dto.DamagePhotosJson,
            ReportedDate = dto.ReportedDate,
            Status = MaintenanceStatusConstants.New,
            CreatedAt = SystemTime.UtcNow
        };

        await _unitOfWork.MaintenanceRequests.AddAsync(request);
        await _unitOfWork.SaveChangesAsync();

        return ApiResponse<int>.Success(request.RequestID, "تم إنشاء طلب الصيانة بنجاح");
    }

    public async Task<ApiResponse<bool>> UpdateMaintenanceRequestAsync(int id, UpdateMaintenanceRequestDto dto, int userId)
    {
        var queries = await _access.ForCurrentOperationAsync();
        var request = await queries.Query(_unitOfWork.MaintenanceRequests)
            .FirstOrDefaultAsync(r => r.RequestID == id && !r.IsDeleted);
        if (request == null || request.IsDeleted)
            return ApiResponse<bool>.Fail("طلب الصيانة غير موجود");

        request.Status = dto.Status;
        // Optionally save notes or other details if added to entity later
        request.UpdatedAt = SystemTime.UtcNow;

        _unitOfWork.MaintenanceRequests.Update(request);
        await _unitOfWork.SaveChangesAsync();

        return ApiResponse<bool>.Success(true, "تم تحديث حالة طلب الصيانة بنجاح");
    }

    public async Task<ApiResponse<MaintenanceRequestDto>> GetMaintenanceRequestByIdAsync(int id)
    {
        var queries = await _access.ForCurrentOperationAsync();
        var dto = await ProjectRequests(queries.Query(_unitOfWork.MaintenanceRequests)
            .Where(r => r.RequestID == id && !r.IsDeleted), queries).FirstOrDefaultAsync();
        if (dto == null)
            return ApiResponse<MaintenanceRequestDto>.Fail("طلب الصيانة غير موجود");

        return ApiResponse<MaintenanceRequestDto>.Success(dto);
    }

    public async Task<ApiResponse<List<MaintenanceRequestDto>>> GetRequestsByPropertyAsync(int propertyId)
    {
        var queries = await _access.ForCurrentOperationAsync();
        var query = queries.Query(_unitOfWork.MaintenanceRequests).Where(r => !r.IsDeleted);
        if (propertyId > 0)
            query = query.Where(r => r.PropertyID == propertyId);

        var requests = await ProjectRequests(query.OrderByDescending(r => r.ReportedDate), queries).ToListAsync();
        return ApiResponse<List<MaintenanceRequestDto>>.Success(requests);
    }

    public async Task<ApiResponse<List<MaintenanceRequestDto>>> GetAllMaintenanceRequestsAsync()
    {
        var queries = await _access.ForCurrentOperationAsync();
        var requests = await ProjectRequests(queries.Query(_unitOfWork.MaintenanceRequests)
            .Where(r => !r.IsDeleted).OrderByDescending(r => r.ReportedDate), queries).ToListAsync();
        return ApiResponse<List<MaintenanceRequestDto>>.Success(requests);
    }

    private IQueryable<Tenant> ReferenceableTenants(IPensionDataQuery queries)
    {
        var contracts = queries.Query(_unitOfWork.LeaseContracts);
        // Tenants have no branch owner. Preserve first linkage and shared-party contexts,
        // without granting access to their other contracts or master profiles.
        return _unitOfWork.Tenants.Query().Where(t => !t.IsDeleted &&
            (!t.LeaseContracts.Any() || contracts.Any(c => c.TenantID == t.TenantID)));
    }

    private IQueryable<MaintenanceRequestDto> ProjectRequests(IQueryable<MaintenanceRequest> requests, IPensionDataQuery queries)
    {
        var units = queries.Query(_unitOfWork.PropertyUnits).Where(u => !u.IsDeleted);
        var tenants = ReferenceableTenants(queries);
        return requests.AsNoTracking().Select(r => new MaintenanceRequestDto
        {
            RequestID = r.RequestID,
            PropertyID = r.PropertyID,
            PropertyName = r.Property != null ? r.Property.PropertyName : string.Empty,
            // Legacy inconsistent references must not disclose another property's unit.
            UnitID = units.Where(u => u.UnitID == r.UnitID && u.PropertyID == r.PropertyID)
                .Select(u => (int?)u.UnitID).FirstOrDefault(),
            UnitNumber = units.Where(u => u.UnitID == r.UnitID && u.PropertyID == r.PropertyID)
                .Select(u => u.UnitNumber).FirstOrDefault(),
            TenantID = tenants.Where(t => t.TenantID == r.TenantID).Select(t => (int?)t.TenantID).FirstOrDefault(),
            TenantName = tenants.Where(t => t.TenantID == r.TenantID).Select(t => t.FullName).FirstOrDefault(),
            Priority = r.Priority,
            Description = r.Description,
            Status = r.Status,
            ReportedDate = r.ReportedDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
        });
    }

    // ----------------------------------------------------------------------
    // WORK ORDERS
    // ----------------------------------------------------------------------

    public async Task<ApiResponse<int>> CreateWorkOrderAsync(CreateWorkOrderDto dto, int userId)
    {
        var queries = await _access.ForCurrentOperationAsync();
        var request = await queries.Query(_unitOfWork.MaintenanceRequests)
            .FirstOrDefaultAsync(r => r.RequestID == dto.RequestID && !r.IsDeleted);
        if (request == null || request.IsDeleted)
            return ApiResponse<int>.Fail("طلب الصيانة غير موجود");

        var workOrder = new WorkOrder
        {
            RequestID = dto.RequestID,
            AssignedContractor = dto.AssignedContractor,
            EstimatedCost = dto.EstimatedCost,
            ActualCost = 0,
            CreatedAt = SystemTime.UtcNow
        };

        await _unitOfWork.WorkOrders.AddAsync(workOrder);
        
        // Update request status
        if (request.Status == MaintenanceStatusConstants.New)
        {
            request.Status = MaintenanceStatusConstants.InProgress;
            _unitOfWork.MaintenanceRequests.Update(request);
        }

        await _unitOfWork.SaveChangesAsync();

        return ApiResponse<int>.Success(workOrder.WorkOrderID, "تم إنشاء أمر العمل بنجاح");
    }

    public async Task<ApiResponse<bool>> UpdateWorkOrderAsync(int id, UpdateWorkOrderDto dto, int userId)
    {
        var queries = await _access.ForCurrentOperationAsync();
        var workOrder = await queries.Query(_unitOfWork.WorkOrders)
            .FirstOrDefaultAsync(w => w.WorkOrderID == id && !w.IsDeleted);
        if (workOrder == null || workOrder.IsDeleted)
            return ApiResponse<bool>.Fail("أمر العمل غير موجود");

        var request = await queries.Query(_unitOfWork.MaintenanceRequests)
            .FirstOrDefaultAsync(r => r.RequestID == workOrder.RequestID && !r.IsDeleted);
        if (request == null)
            return ApiResponse<bool>.Fail("طلب الصيانة غير موجود");

        workOrder.ActualCost = dto.ActualCost;
        workOrder.CompletionDate = dto.CompletionDate;
        workOrder.InvoiceFilePath = dto.InvoiceFilePath;
        workOrder.CompletionCertPath = dto.CompletionCertPath;
        workOrder.UpdatedAt = SystemTime.UtcNow;

        _unitOfWork.WorkOrders.Update(workOrder);

        // Check if request should be marked completed
        request.Status = MaintenanceStatusConstants.Completed;
        _unitOfWork.MaintenanceRequests.Update(request);

        await _unitOfWork.SaveChangesAsync();



        return ApiResponse<bool>.Success(true, "تم تحديث أمر العمل بنجاح");
    }

    public async Task<ApiResponse<WorkOrderDto>> GetWorkOrderByIdAsync(int id)
    {
        var queries = await _access.ForCurrentOperationAsync();
        var dto = await queries.Query(_unitOfWork.WorkOrders).AsNoTracking()
            .Where(w => w.WorkOrderID == id && !w.IsDeleted)
            .Select(w => new WorkOrderDto
            {
                WorkOrderID = w.WorkOrderID,
                RequestID = w.RequestID,
                AssignedContractor = w.AssignedContractor,
                EstimatedCost = w.EstimatedCost,
                ActualCost = w.ActualCost,
                CompletionDate = w.CompletionDate.HasValue ? w.CompletionDate.Value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : null,
                InvoiceFilePath = w.InvoiceFilePath,
                CompletionCertPath = w.CompletionCertPath
            }).FirstOrDefaultAsync();
        if (dto == null)
            return ApiResponse<WorkOrderDto>.Fail("أمر العمل غير موجود");

        return ApiResponse<WorkOrderDto>.Success(dto);
    }

    public async Task<ApiResponse<List<WorkOrderDto>>> GetWorkOrdersByRequestAsync(int requestId)
    {
        var queries = await _access.ForCurrentOperationAsync();
        var workOrders = await queries.Query(_unitOfWork.WorkOrders).AsNoTracking()
            .Where(w => w.RequestID == requestId && !w.IsDeleted)
            .Select(w => new WorkOrderDto
            {
                WorkOrderID = w.WorkOrderID,
                RequestID = w.RequestID,
                AssignedContractor = w.AssignedContractor,
                EstimatedCost = w.EstimatedCost,
                ActualCost = w.ActualCost,
                CompletionDate = w.CompletionDate.HasValue ? w.CompletionDate.Value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : null,
                InvoiceFilePath = w.InvoiceFilePath,
                CompletionCertPath = w.CompletionCertPath
            })
            .ToListAsync();

        return ApiResponse<List<WorkOrderDto>>.Success(workOrders);
    }
}
