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
        var transactionId = dbContext.Database.CurrentTransaction?.TransactionId;

        dbContext.Set<OutboxMessage>().Add(
            OutboxMessage.Create(@event, transactionId, _timeProvider.GetUtcNow().UtcDateTime));
    }
}
