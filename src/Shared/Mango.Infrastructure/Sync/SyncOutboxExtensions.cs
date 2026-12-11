using EventBus.Events;
using Mango.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Mango.Infrastructure.Sync;

public static class SyncOutboxExtensions
{
    // A closed SyncEvent<TData>'s outbox EventType starts with the open type's full name.
    private static readonly string SyncEventTypePrefix = typeof(SyncEvent<>).FullName!;

    /// <summary>
    /// Detaches the sync events this context would write on its next save, and leaves every other
    /// pending outbox row. For a handler that gives up on its tracked changes (for example after a
    /// concurrency conflict) and then saves again on the same context.
    /// </summary>
    public static void DiscardPendingSyncEvents(this DbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);

        var pending = dbContext.ChangeTracker.Entries<OutboxMessage>()
            .Where(e => e.State == EntityState.Added
                && e.Entity.EventType.StartsWith(SyncEventTypePrefix, StringComparison.Ordinal))
            .ToList();

        foreach (var entry in pending)
        {
            entry.State = EntityState.Detached;
        }
    }
}
