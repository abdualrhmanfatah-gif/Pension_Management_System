using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Documents;

using PensionMS.Core.Entities.Security;

namespace PensionMS.Core.Entities.Investment;

/// <summary>
/// تقييم الأصول
/// </summary>
public class AssetValuation : AuditableEntity
{
    [Key]
    public int ValuationID { get; set; }

    public int PropertyID { get; set; }
    [ForeignKey(nameof(PropertyID))]
    public virtual InvestmentProperty Property { get; set; } = null!;

    public DateTime ValuationDate { get; set; }
    public decimal MarketValue { get; set; }

    [MaxLength(200)]
    public string? ValuedBy { get; set; }

    public string? ValuationReportPath { get; set; }


    public virtual User? CreatedByUser { get; set; }

    public virtual User? UpdatedByUser { get; set; }

    public byte[]? RowVersion { get; set; }

    public virtual ICollection<Document> Documents { get; set; } = new HashSet<Document>();
}
