namespace PensionMS.Core.Entities;

/// <summary>
/// Shared audit fields for entities that own all four columns.
/// Deliberately not registered as an EF Core entity type: mapping its derived
/// entities directly keeps their existing tables, columns and FKs unchanged.
/// </summary>
public abstract class AuditableEntity
{
    public DateTime CreatedAt { get; set; } = SystemTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
    public int? CreatedByUserID { get; set; }
    public int? UpdatedByUserID { get; set; }
}
