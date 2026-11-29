using PensionMS.Core.Entities.Pension.Beneficiaries;
namespace PensionMS.Core.Entities.Lookups;

/// <summary>
/// الحالة الاجتماعية
/// </summary>
public class SocialStatus
{
    public int SocialStatusID { get; set; }

    public string StatusName { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = SystemTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }

    public virtual ICollection<Retiree> Retirees { get; set; } = new List<Retiree>();
    public virtual ICollection<EntitledPerson> EntitledPersons { get; set; } = new List<EntitledPerson>();
}
