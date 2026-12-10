using EventBus.Events;
using Microsoft.EntityFrameworkCore;

namespace Mango.Infrastructure.Outbox;

/// <summary>
/// Writes an outbox row into a context's unit of work. Every writer goes through it (the
/// <see cref="IOutbox"/>, the sync interceptor), so the relay, the trace context and the signal treat
/// all rows alike.
/// </summary>
internal static class OutboxWriter
{
    /// <summary>
    /// Adds <paramref name="event"/>'s row, stamped with the current transaction and time. Nothing is
    /// written until the context saves; no de-duplication is done here.
    /// </summary>
    internal static void Add(DbContext dbContext, IntegrationEvent @event, TimeProvider timeProvider)
    {
        var transactionId = dbContext.Database.CurrentTransaction?.TransactionId;

        dbContext.Set<OutboxMessage>().Add(
            OutboxMessage.Create(@event, transactionId, timeProvider.GetUtcNow().UtcDateTime));
    }
}
