using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Documents;
using PensionMS.Core.Entities.Lookups;
using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Payments;

/// <summary>
/// كشف صرف المعاشات
/// </summary>
public class SalaryPaymentBatch : AuditableEntity
{
    public int BatchID { get; set; }

    public int BankID { get; set; }
    public virtual Bank Bank { get; set; } = null!;

    public int ImportedByUserID { get; set; }
    public virtual User ImportedByUser { get; set; } = null!;

    public int? ApprovedByUserID { get; set; }
    public virtual User? ApprovedByUser { get; set; }

    public string? BatchNumber { get; set; }
    public DateTime BatchMonth { get; set; }
    public DateTime ReceivedDate { get; set; }
    public int TotalCount { get; set; }
    public decimal TotalAmount { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTime? ApprovedAt { get; set; }
    public string? Notes { get; set; }

    public virtual User? CreatedByUser { get; set; }

    public virtual User? UpdatedByUser { get; set; }

    public virtual ICollection<SalaryPaymentItem> SalaryPaymentItems { get; set; } = new List<SalaryPaymentItem>();
    public virtual ICollection<Document> Documents { get; set; } = new List<Document>();
}
