using EventBus.Events;
using Mango.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using System.Reflection;

namespace Mango.Infrastructure.Sync;

/// <summary>
/// Re-publishes the current state of a context's sync sources, for a consumer that is empty or has
/// lost events.
/// </summary>
public interface ISyncSnapshotPublisher<TDbContext> where TDbContext : DbContext
{
    /// <summary>
    /// Enqueues a <see cref="SyncEvent{TData}"/> per row (soft-deleted rows included) at its current
    /// revision, without bumping it, and saves once. Sync types are published in model order.
    /// </summary>
    /// <param name="dataTypes">The sync names (<c>typeof(TData).Name</c>) to publish; <see langword="null"/> means all.</param>
    /// <returns>The number of events enqueued.</returns>
    Task<int> PublishAsync(IReadOnlyCollection<string>? dataTypes, CancellationToken cancellationToken);
}

public sealed class SyncSnapshotPublisher<TDbContext>(TDbContext dbContext, SyncEpochCache epochCache, TimeProvider timeProvider)
    : ISyncSnapshotPublisher<TDbContext> where TDbContext : DbContext
{
    private static readonly MethodInfo EnqueueTypeMethod = typeof(SyncSnapshotPublisher<TDbContext>)
        .GetMethod(nameof(EnqueueTypeAsync), BindingFlags.Instance | BindingFlags.NonPublic)!;

    public async Task<int> PublishAsync(IReadOnlyCollection<string>? dataTypes, CancellationToken cancellationToken)
    {
        var epoch = epochCache.GetOrLoad(dbContext);
        var count = 0;

        // Root types only: query filters and the table apply to the hierarchy root.
        foreach (var entityType in dbContext.Model.GetEntityTypes().Where(t => t.BaseType is null))
        {
            if (SyncSource.FindDataType(entityType.ClrType) is not { } dataType
                || (dataTypes is not null && !dataTypes.Contains(dataType.Name)))
            {
                continue;
            }

            var task = (Task<int>)EnqueueTypeMethod.MakeGenericMethod(entityType.ClrType, dataType)
                .Invoke(this, [epoch, cancellationToken])!;
            count += await task;
        }

        if (count > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return count;
    }

    private async Task<int> EnqueueTypeAsync<TEntity, TData>(Guid epoch, CancellationToken cancellationToken)
        where TEntity : class, ISyncSource<TData>
        where TData : class, ISyncData
    {
        var rows = await dbContext.Set<TEntity>().IgnoreQueryFilters().AsNoTracking().ToListAsync(cancellationToken);

        foreach (var row in rows)
        {
            OutboxWriter.Add(dbContext, new SyncEvent<TData>(epoch, row.Revision, row.IsDeleted, row.ToSyncData()), timeProvider);
        }

        return rows.Count;
    }
}
