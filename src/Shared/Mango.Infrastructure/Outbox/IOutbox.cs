using EventBus.Events;

namespace Mango.Infrastructure.Outbox;

/// <summary>
/// Records integration events in the service's own database instead of publishing them.
/// </summary>
/// <remarks>
/// Call <see cref="Enqueue"/> before the handler's <c>SaveChangesAsync</c>: the event is written by
/// that save, in the same transaction as the business change, so either both commit or neither
/// does. Once the transaction commits, <see cref="OutboxRelay{TDbContext}"/> publishes it and
/// retries until the broker confirms it.
/// </remarks>
public interface IOutbox
{
    /// <summary>Adds the event to the current unit of work. Nothing is written until the caller saves.</summary>
    void Enqueue(IntegrationEvent @event);
}
