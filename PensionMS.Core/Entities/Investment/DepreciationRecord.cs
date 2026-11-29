using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Financial;

using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Investment;

/// <summary>
/// سجل الإهلاك
/// </summary>
public class DepreciationRecord : AuditableEntity
{
    [Key]
    public int DeprecID { get; set; }

    public int PropertyID { get; set; }
    [ForeignKey(nameof(PropertyID))]
    public virtual InvestmentProperty Property { get; set; } = null!;

    public int FiscalYearID { get; set; }
    [ForeignKey(nameof(FiscalYearID))]
    public virtual FiscalYear FiscalYear { get; set; } = null!;

    public decimal DepreciationRate { get; set; }
    public decimal DepreciationAmount { get; set; }
    public decimal NetBookValue { get; set; }


    public virtual User? CreatedByUser { get; set; }

    public virtual User? UpdatedByUser { get; set; }

    public byte[]? RowVersion { get; set; }
}
