using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using PensionMS.Core.Entities;

using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Investment;

/// <summary>
/// جدول الدفعات
/// </summary>
public class PaymentSchedule : AuditableEntity
{
    [Key]
    public int ScheduleID { get; set; }

    public int ContractID { get; set; }
    [ForeignKey(nameof(ContractID))]
    public virtual LeaseContract LeaseContract { get; set; } = null!;

    public DateTime DueDate { get; set; }
    public decimal ExpectedAmount { get; set; }
    public decimal PaidAmount { get; set; }

    [MaxLength(50)]
    public string Status { get; set; } = "Pending"; // Pending, Paid, Overdue


    public virtual User? CreatedByUser { get; set; }

    public virtual User? UpdatedByUser { get; set; }

    public byte[]? RowVersion { get; set; }
}
