using PensionMS.Core.Interfaces;

namespace PensionMS.Core.Entities;

/// <summary>
/// Single audit contract for mapped entities: who/when created and modified, plus
/// soft-delete state. Implementing <see cref="ISoftDeletable"/> here makes deriving from
/// this type the one opt-in to the global query filter, the DeletedByUserID → User FK
/// and the repository hard-delete guard.
/// Deliberately not registered as an EF Core entity type: mapping its derived entities
/// directly keeps their existing tables, columns and FKs unchanged.
/// Responsibilities — this type owns field definitions only (Core, no EF reference):
/// <list type="bullet">
/// <item>Value population: <c>PensionDbContext.ApplyAuditFields</c> at SaveChanges. Values a
/// service or seeder already set are never overwritten; missing user IDs stay null when no
/// authenticated user is in scope.</item>
/// <item>Filter/FK conventions: the global ISoftDeletable loops in <c>PensionDbContext</c>.</item>
/// <item>Schema: SQL under scripts/ and plan/; this type does not imply a migration.</item>
/// </list>
/// </summary>
public abstract class AuditableEntity : ISoftDeletable
{
    public DateTime CreatedAt { get; set; } = SystemTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
    public int? CreatedByUserID { get; set; }
    public int? UpdatedByUserID { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }
    public int? DeletedByUserID { get; set; }
}
