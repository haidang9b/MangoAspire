using Microsoft.EntityFrameworkCore;
using System.Linq.Expressions;

namespace Mango.Infrastructure.Sync;

public static class SyncSourceModelExtensions
{
    /// <summary>
    /// The query filter that hides soft-deleted rows. It is named, so an entity can keep named filters
    /// of its own, and <c>IgnoreQueryFilters([SoftDeleteFilter])</c> can skip only this one.
    /// </summary>
    public const string SoftDeleteFilter = "SyncSoftDelete";

    /// <summary>
    /// Maps <c>sync_epoch</c> and, on every entity type implementing <see cref="ISyncSource{TData}"/>,
    /// <c>revision bigint NOT NULL DEFAULT 0</c>, <c>is_deleted boolean NOT NULL DEFAULT false</c> and
    /// a query filter that hides deleted rows. Call it last in <c>OnModelCreating</c>, after every
    /// entity is configured, then add a migration.
    /// </summary>
    public static void ApplySyncSourceConfiguration(this ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfiguration(new SyncEpochConfiguration());

        foreach (var clrType in modelBuilder.Model.GetEntityTypes().Select(e => e.ClrType).ToList())
        {
            if (SyncSource.FindDataType(clrType) is null)
            {
                continue;
            }

            var entity = modelBuilder.Entity(clrType);

            entity.Property(typeof(long), SyncSource.RevisionProperty).HasDefaultValue(0L);
            entity.Property(typeof(bool), SyncSource.IsDeletedProperty).HasDefaultValue(false);
            entity.HasQueryFilter(SoftDeleteFilter, NotDeleted(clrType));
        }
    }

    /// <summary><c>e =&gt; !e.IsDeleted</c> for <paramref name="clrType"/>.</summary>
    private static LambdaExpression NotDeleted(Type clrType)
    {
        var entity = Expression.Parameter(clrType, "e");

        return Expression.Lambda(Expression.Not(Expression.Property(entity, SyncSource.IsDeletedProperty)), entity);
    }
}
