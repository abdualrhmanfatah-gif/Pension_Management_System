using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using PensionMS.Core.Entities.Accounting;
using PensionMS.Core.Entities;

using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Financial;

/// <summary>
/// الفصول المالية (الأرباع السنوية)
/// </summary>
public class Quarter : AuditableEntity
{
    [Key]
    public int QuarterID { get; set; }

    [Required]
    public int FiscalYearID { get; set; }

    [ForeignKey(nameof(FiscalYearID))]
    public virtual FiscalYear FiscalYear { get; set; } = null!;

    [Range(1, 4)]
    public int QuarterNumber { get; set; }

    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }

    public bool IsClosed { get; set; } = false;


    // ISoftDeletable

    // Navigation
    public virtual ICollection<FiscalPeriod> FiscalPeriods { get; set; } = new List<FiscalPeriod>();

    public virtual User? CreatedByUser { get; set; }

    public virtual User? UpdatedByUser { get; set; }
}