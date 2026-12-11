using EventBus.Events;
using Mango.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Mango.Infrastructure.Sync;

/// <summary>
/// The <see cref="ISyncOutbox"/> over a service's scoped <see cref="DbContext"/>, whose save writes the
/// event with the change.
/// </summary>
public sealed class DbContextSyncOutbox(DbContext dbContext, SyncEpochCache epochCache, TimeProvider timeProvider) : ISyncOutbox
{
    public void EnqueueCurrent<TData>(ISyncSource<TData> entity) where TData : class, ISyncData
    {
        ArgumentNullException.ThrowIfNull(entity);

        var @event = new SyncEvent<TData>(epochCache.GetOrLoad(dbContext), entity.Revision, entity.IsDeleted, entity.ToSyncData());

        OutboxWriter.Add(dbContext, @event, timeProvider);
    }
}
