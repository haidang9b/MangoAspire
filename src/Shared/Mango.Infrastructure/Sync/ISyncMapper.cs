namespace Mango.Infrastructure.Sync;

/// <summary>
/// Copies a synced object's data onto the consumer's replica: the one piece of code a consumer writes
/// per synced object. Registered (scoped) by
/// <see cref="SyncConsumerExtensions.AddSync{TData, TReplica, TKey, TMapper, TDbContext}"/>.
/// </summary>
public interface ISyncMapper<TData, TReplica>
{
    /// <summary>
    /// Copies <paramref name="data"/>'s fields onto <paramref name="replica"/>. Side effects such as
    /// indexing go here: <paramref name="replica"/>'s <see cref="ISyncReplica{TKey}.IsDeleted"/> already
    /// holds the event's delete flag, so a tombstone can be told from a live row. The framework then sets
    /// the epoch and revision and saves; if this throws, nothing is saved.
    /// </summary>
    /// <param name="isNew">
    /// <see langword="true"/> for a row the consumer did not hold: <paramref name="replica"/> is a new
    /// instance with only its key and delete flag set.
    /// </param>
    Task ApplyAsync(TData data, TReplica replica, bool isNew, CancellationToken cancellationToken);
}
