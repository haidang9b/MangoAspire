using EventBus.Events;

namespace Mango.Infrastructure.Outbox;

/// <summary>
/// Records integration events in the service's own database instead of publishing them.
/// </summary>
/// <remarks>
/// Call it before the handler's <c>SaveChangesAsync</c>: the event is written by that save, in the
/// same transaction as the business change, so either both commit or neither does. Once the
/// transaction commits, <see cref="OutboxRelay{TDbContext}"/> publishes it and retries until the
/// broker confirms it. Both methods are idempotent on the event's <see cref="IntegrationEvent.Id"/>.
/// </remarks>
public interface IOutbox
{
    /// <summary>
    /// Adds the event to the current unit of work; a no-op if an event with the same Id is already
    /// tracked. Nothing is written until the caller saves. For a handler that a redelivered message
    /// can run again, use <see cref="EnqueueAsync"/>.
    /// </summary>
    void Enqueue(IntegrationEvent @event);

    /// <summary>
    /// Like <see cref="Enqueue"/>, but also skips an event whose Id is already stored, in any state,
    /// so replaying a handler that re-sends the same event (a deterministic Id) neither fails on the
    /// primary key nor publishes it twice. A stored row is never changed.
    /// </summary>
    Task EnqueueAsync(IntegrationEvent @event, CancellationToken cancellationToken = default);
}
