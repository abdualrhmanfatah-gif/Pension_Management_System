using System.ComponentModel.DataAnnotations;
using PensionMS.Core.Entities;

using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Investment;

/// <summary>
/// نوع الاستثمار
/// </summary>
public class InvestmentType : AuditableEntity
{
    [Key]
    public int TypeID { get; set; }

    [Required]
    [MaxLength(100)]
    public string TypeName { get; set; } = string.Empty;

    [MaxLength(20)]
    public string? Code { get; set; }

    [MaxLength(500)]
    public string? Description { get; set; }


    public virtual User? CreatedByUser { get; set; }

    public virtual User? UpdatedByUser { get; set; }

    public byte[]? RowVersion { get; set; }

    public virtual ICollection<InvestmentProject> Projects { get; set; } = new List<InvestmentProject>();
}
