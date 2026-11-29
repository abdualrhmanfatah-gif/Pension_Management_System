using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Financial;
using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Accounting;

/// <summary>
/// الفترة المحاسبية — تقسيم السنة المالية إلى فترات (  ربع سنوية)
/// </summary>
public class FiscalPeriod : AuditableEntity
{
    [Key]
    public int PeriodID { get; set; }


    public int FiscalYearID { get; set; }

    /// <summary>معرف الفصل المالي (FK → Quarter)</summary>
    public int? QuarterID { get; set; }

    [Required, MaxLength(50)]
    public string PeriodName { get; set; } = string.Empty;

    public int PeriodNumber { get; set; }

    public DateTime StartDate { get; set; }

    public DateTime EndDate { get; set; }

    public bool IsClosed { get; set; }

    public int? ClosedByUserID { get; set; }

    public DateTime? ClosedAt { get; set; }


    // ISoftDeletable

    // Navigation properties
    [ForeignKey(nameof(FiscalYearID))]
    public virtual FiscalYear? FiscalYear { get; set; }

    [ForeignKey(nameof(QuarterID))]
    public virtual Quarter? Quarter { get; set; }

    [ForeignKey(nameof(ClosedByUserID))]
    public virtual User? ClosedByUser { get; set; }

    public virtual User? CreatedByUser { get; set; }

    public virtual User? UpdatedByUser { get; set; }
}