using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using PensionMS.Core.Entities;

using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Investment;

/// <summary>
/// أوامر العمل (الصيانة)
/// </summary>
public class WorkOrder : AuditableEntity
{
    [Key]
    public int WorkOrderID { get; set; }

    public int RequestID { get; set; }
    [ForeignKey(nameof(RequestID))]
    public virtual MaintenanceRequest MaintenanceRequest { get; set; } = null!;

    [MaxLength(200)]
    public string? AssignedContractor { get; set; }

    public decimal EstimatedCost { get; set; }
    public decimal ActualCost { get; set; }

    public DateTime? CompletionDate { get; set; }

    public string? InvoiceFilePath { get; set; }
    public string? CompletionCertPath { get; set; }


    public virtual User? CreatedByUser { get; set; }

    public virtual User? UpdatedByUser { get; set; }

    public byte[]? RowVersion { get; set; }
}
