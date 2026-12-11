using Microsoft.EntityFrameworkCore;
using System.Collections.Concurrent;

namespace Mango.Infrastructure.Sync;

/// <summary>
/// The <see cref="SyncEpoch"/> of each source database, read once per process. Singleton, keyed by
/// the context's CLR type (one database per context type).
/// </summary>
public sealed class SyncEpochCache
{
    private readonly ConcurrentDictionary<Type, Guid> _epochs = new();

    /// <summary>
    /// The cached epoch, or reads it on first use. Synchronous, because the sync interceptor needs it
    /// inside <c>SavingChanges</c>; call <see cref="EnsureAsync"/> at start-up so that read never
    /// happens in a request.
    /// </summary>
    /// <exception cref="InvalidOperationException">The <c>sync_epoch</c> row is missing.</exception>
    public Guid GetOrLoad(DbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);

        return _epochs.GetOrAdd(dbContext.GetType(), static (contextType, context) =>
            context.Set<SyncEpoch>().AsNoTracking().SingleOrDefault(e => e.Id == SyncEpoch.SingletonId)?.Epoch
                ?? throw new InvalidOperationException(
                    $"The sync_epoch row is missing from {contextType.Name}'s database: apply its migrations, or call SyncEpochCache.EnsureAsync at start-up."),
            dbContext);
    }

    /// <summary>
    /// Reads the epoch and caches it, first inserting the row with a new epoch if it is missing: for
    /// InMemory and development databases, where no migration inserted it. Saves
    /// <paramref name="dbContext"/>, so pass one with no other pending changes.
    /// </summary>
    public async Task<Guid> EnsureAsync(DbContext dbContext, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dbContext);

        var epochs = dbContext.Set<SyncEpoch>();
        var row = await epochs.AsNoTracking().SingleOrDefaultAsync(e => e.Id == SyncEpoch.SingletonId, cancellationToken);

        if (row is null)
        {
            row = new SyncEpoch { Epoch = Guid.NewGuid() };
            epochs.Add(row);
            await dbContext.SaveChangesAsync(cancellationToken);
            dbContext.Entry(row).State = EntityState.Detached;
        }

        _epochs[dbContext.GetType()] = row.Epoch;

        return row.Epoch;
    }
}
