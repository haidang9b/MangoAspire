using EventBus.Abstractions;
using EventBus.Events;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Globalization;

namespace Mango.Infrastructure.Sync;

/// <summary>
/// Applies a <see cref="SyncEvent{TData}"/> to the consumer's <typeparamref name="TReplica"/>: the one
/// integration handler every synced object shares, subscribed by
/// <see cref="SyncConsumerExtensions.AddSync{TData, TReplica, TKey, TMapper, TDbContext}"/>.
/// </summary>
/// <remarks>
/// <para>
/// The replica is found by key past every query filter, so a tombstone is found too. An event whose
/// epoch differs from the replica's, or a replica with no epoch, applies whatever its revision, and the
/// replica adopts the epoch: the source was recreated and its revisions started again. Within the same
/// epoch an event applies only if its revision is higher than the replica's, or the replica has none;
/// an equal revision is stale, so a redelivery or a snapshot changes nothing.
/// </para>
/// <para>
/// A missing replica is created, for a delete too: the tombstone stops an older upsert delivered later
/// from bringing the row back.
/// </para>
/// <para>
/// Read, check, then write is safe only while the consumer handles one message at a time, which is
/// RabbitMQ.Client's default dispatch. Concurrent dispatch would need a conditional update.
/// </para>
/// </remarks>
public sealed class SyncEventHandler<TData, TReplica, TKey, TMapper, TDbContext>(
    TDbContext dbContext,
    TMapper mapper,
    ILogger<SyncEventHandler<TData, TReplica, TKey, TMapper, TDbContext>> logger)
    : IIntegrationEventHandler<SyncEvent<TData>>
    where TData : class, ISyncData
    where TReplica : class, ISyncReplica<TKey>, new()
    where TKey : IParsable<TKey>
    where TMapper : ISyncMapper<TData, TReplica>
    where TDbContext : DbContext
{
    public async Task HandleAsync(SyncEvent<TData> @event, CancellationToken cancellationToken)
    {
        var key = TKey.Parse(@event.Data.SyncKey, CultureInfo.InvariantCulture);

        var replica = await dbContext.Set<TReplica>()
            .IgnoreQueryFilters()
            .SingleOrDefaultAsync(r => EF.Property<TKey>(r, nameof(ISyncReplica<TKey>.Id)).Equals(key), cancellationToken);

        if (replica is not null && IsStale(replica, @event))
        {
            logger.LogDebug("Skipped stale {DataType} {SyncKey}: revision {Revision} is not newer than {CurrentRevision}",
                typeof(TData).Name, @event.Data.SyncKey, @event.Revision, replica.SourceRevision);
            return;
        }

        var isNew = replica is null;
        replica ??= new TReplica { Id = key };

        // Set before the mapper runs, so a mapper with side effects can tell a tombstone from a live row.
        replica.IsDeleted = @event.IsDeleted;

        await mapper.ApplyAsync(@event.Data, replica, isNew, cancellationToken);

        // Asserted again, so a mapper cannot clobber the tombstone.
        replica.IsDeleted = @event.IsDeleted;

        replica.SourceEpoch = @event.Epoch;
        replica.SourceRevision = @event.Revision;

        if (isNew)
        {
            dbContext.Set<TReplica>().Add(replica);
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Applied {DataType} {SyncKey}: revision {Revision}, deleted {IsDeleted}, new {IsNew}",
            typeof(TData).Name, @event.Data.SyncKey, @event.Revision, @event.IsDeleted, isNew);
    }

    private static bool IsStale(TReplica replica, SyncEvent<TData> @event)
        => replica.SourceEpoch == @event.Epoch
            && replica.SourceRevision is { } revision
            && @event.Revision <= revision;
}
