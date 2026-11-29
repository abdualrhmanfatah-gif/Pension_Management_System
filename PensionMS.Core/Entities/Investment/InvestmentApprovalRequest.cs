using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using PensionMS.Core.Entities;
using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Investment;

/// <summary>
/// طلبات الاعتماد الاستثماري
/// </summary>
public class InvestmentApprovalRequest : AuditableEntity
{
    [Key]
    public int ApprovalID { get; set; }

    [Required]
    [MaxLength(100)]
    public string EntityType { get; set; } = string.Empty; // Project, Property, Contract, Expense

    public int EntityID { get; set; }

    public int RequestedByUserID { get; set; }
    [ForeignKey(nameof(RequestedByUserID))]
    public virtual User RequestedBy { get; set; } = null!;

    [MaxLength(100)]
    public string? WorkflowStage { get; set; }

    public string? DecisionHistory { get; set; } // JSON list of decisions

    [MaxLength(50)]
    public string Status { get; set; } = "Pending"; // Pending, Approved, Rejected, MoreInfo


    public virtual User? CreatedByUser { get; set; }

    public virtual User? UpdatedByUser { get; set; }

    public byte[]? RowVersion { get; set; }
}
