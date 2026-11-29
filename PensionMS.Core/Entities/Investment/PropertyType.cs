using System.ComponentModel.DataAnnotations;
using PensionMS.Core.Entities;

using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Investment;

/// <summary>
/// نوع العقار
/// </summary>
public class PropertyType : AuditableEntity
{
    [Key]
    public int TypeID { get; set; }

    [Required]
    [MaxLength(100)]
    public string TypeName { get; set; } = string.Empty;


    public virtual User? CreatedByUser { get; set; }

    public virtual User? UpdatedByUser { get; set; }

    public byte[]? RowVersion { get; set; }

    public virtual ICollection<InvestmentProperty> Properties { get; set; } = new List<InvestmentProperty>();
}
