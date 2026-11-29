using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using PensionMS.Core.Entities;
using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Investment;

/// <summary>
/// محفظة استثمارية
/// </summary>
public class InvestmentPortfolio : AuditableEntity
{
    [Key]
    public int PortfolioID { get; set; }

    [Required]
    [MaxLength(200)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(1000)]
    public string? Description { get; set; }

    public int ManagerUserID { get; set; }
    [ForeignKey(nameof(ManagerUserID))]
    public virtual User Manager { get; set; } = null!;

    public decimal TotalTargetCapital { get; set; }


    public virtual User? CreatedByUser { get; set; }

    public virtual User? UpdatedByUser { get; set; }

    public byte[]? RowVersion { get; set; }

    public virtual ICollection<InvestmentProject> Projects { get; set; } = new List<InvestmentProject>();
}
