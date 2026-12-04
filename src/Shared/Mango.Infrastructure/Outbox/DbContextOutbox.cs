using EventBus.Events;
using Microsoft.EntityFrameworkCore;

namespace Mango.Infrastructure.Outbox;

/// <summary>
/// The <see cref="IOutbox"/> over a service's scoped <see cref="DbContext"/>: the same instance the
/// handler saves, which is what makes the event and the business change one transaction.
/// </summary>
public sealed class DbContextOutbox(DbContext dbContext, TimeProvider? timeProvider = null) : IOutbox
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public void Enqueue(IntegrationEvent @event)
    {
        ArgumentNullException.ThrowIfNull(@event);

        if (!IsTracked(@event.Id))
        {
            Add(@event);
        }
    }

    public async Task EnqueueAsync(IntegrationEvent @event, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(@event);

        // Inside the handler's transaction, so a row committed by an earlier run of the same
        // handler is seen. A row that has already been pruned is not: that replay publishes again.
        if (IsTracked(@event.Id)
            || await dbContext.Set<OutboxMessage>().AnyAsync(m => m.Id == @event.Id, cancellationToken))
        {
            return;
        }

        Add(@event);
    }

    private bool IsTracked(Guid id)
        => dbContext.ChangeTracker.Entries<OutboxMessage>().Any(e => e.Entity.Id == id);

    private void Add(IntegrationEvent @event)
    {
        var transactionId = dbContext.Database.CurrentTransaction?.TransactionId;

        dbContext.Set<OutboxMessage>().Add(
            OutboxMessage.Create(@event, transactionId, _timeProvider.GetUtcNow().UtcDateTime));
    }
}
