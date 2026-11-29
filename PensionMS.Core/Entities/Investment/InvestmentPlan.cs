using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Financial;

using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Investment;

/// <summary>
/// خطة الاستثمار السنوية
/// </summary>
public class InvestmentPlan : AuditableEntity
{
    [Key]
    public int PlanID { get; set; }

    public int ProjectID { get; set; }
    [ForeignKey(nameof(ProjectID))]
    public virtual InvestmentProject Project { get; set; } = null!;

    public int FiscalYearID { get; set; }
    [ForeignKey(nameof(FiscalYearID))]
    public virtual FiscalYear FiscalYear { get; set; } = null!;

    public decimal PlannedAmount { get; set; }
    public decimal ActualSpent { get; set; }


    public virtual User? CreatedByUser { get; set; }

    public virtual User? UpdatedByUser { get; set; }

    public byte[]? RowVersion { get; set; }
}
