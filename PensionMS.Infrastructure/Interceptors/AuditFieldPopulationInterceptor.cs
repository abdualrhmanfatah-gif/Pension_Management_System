using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PensionMS.Core.Entities;
using PensionMS.Core.Entities.Audit;
using PensionMS.Core.Interfaces;
using PensionMS.Infrastructure.Data;

namespace PensionMS.Infrastructure.Interceptors;

/// <summary>
/// Single owner of audit-field population for functional entities.
/// This interceptor owns field population only. It does not write AuditLog,
/// make business decisions, or check business permissions.
/// </summary>
internal sealed class AuditFieldPopulationInterceptor(IAuditActor? auditActor) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Apply(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Apply(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void Apply(DbContext? context)
    {
        if (context is not PensionDbContext dbContext)
            return;

        var functionalEntries = dbContext.ChangeTracker.Entries()
            .Where(entry => !IsExcluded(entry.Entity))
            .ToList();

        if (functionalEntries.Count == 0)
            return;

        var actor = auditActor?.GetActorId() ?? 0;
        if (actor <= 0)
            throw new InvalidOperationException("لا يمكن حفظ كيانات النظام دون مستخدم حقيقي مصادق عليه.");

        var now = SystemTime.UtcNow;

        foreach (var entry in functionalEntries)
        {
            if (entry.State == EntityState.Deleted && entry.Entity is ISoftDeletable)
                throw new InvalidOperationException("الحذف الفعلي لكيانات النظام غير مسموح؛ يجب استخدام الحذف المنطقي.");

            if (entry.State == EntityState.Modified && entry.Entity is ISoftDeletable softDeletable)
            {
                var wasDeleted = GetBoolean(entry, nameof(ISoftDeletable.IsDeleted), original: true);
                var isDeleted = softDeletable.IsDeleted;

                if (wasDeleted && isDeleted)
                    throw new InvalidOperationException("السجل محذوف مسبقًا؛ لا يمكن تعديله قبل استعادته.");

                if (wasDeleted && !isDeleted)
                {
                    // Restore is executed by a dedicated service operation. The interceptor
                    // only records the resulting metadata.
                    SetIfExists(entry, "DeletedAt", null);
                    SetIfExists(entry, "DeletedByUserID", null);
                    SetIfExists(entry, "UpdatedAt", now);
                    SetIfExists(entry, "UpdatedByUserID", actor);
                    continue;
                }

                if (!wasDeleted && isDeleted)
                {
                    SetIfExists(entry, "UpdatedAt", now);
                    SetIfExists(entry, "UpdatedByUserID", actor);
                    SetIfExists(entry, "DeletedAt", now);
                    SetIfExists(entry, "DeletedByUserID", actor);
                    continue;
                }
            }

            if (entry.State == EntityState.Modified)
            {
                if (HasChanged(entry, "CreatedAt"))
                    throw new InvalidOperationException("بيانات الإنشاء غير قابلة للتعديل.");

                if (HasChanged(entry, "CreatedByUserID"))
                    throw new InvalidOperationException("بيانات الإنشاء غير قابلة للتعديل.");

                SetIfExists(entry, "UpdatedAt", now);
                SetIfExists(entry, "UpdatedByUserID", actor);
            }
            else if (entry.State == EntityState.Added)
            {
                SetIfExists(entry, "CreatedAt", now);
                SetIfExists(entry, "CreatedByUserID", actor);
            }
        }
    }

    private static bool IsExcluded(object entity) =>
        entity is AuditLog or ImmutableAuditLog;

    private static bool HasChanged(EntityEntry entry, string propertyName)
    {
        if (entry.Metadata.FindProperty(propertyName) is null)
            return false;

        var property = entry.Property(propertyName);
        return !Equals(property.OriginalValue, property.CurrentValue);
    }

    private static bool GetBoolean(EntityEntry entry, string propertyName, bool original)
    {
        if (entry.Metadata.FindProperty(propertyName) is null)
            return false;

        var value = original
            ? entry.Property(propertyName).OriginalValue
            : entry.Property(propertyName).CurrentValue;

        return value is true;
    }

    private static void SetIfExists(EntityEntry entry, string propertyName, object? value)
    {
        if (entry.Metadata.FindProperty(propertyName) is null)
            return;

        entry.Property(propertyName).CurrentValue = value;
    }
}
