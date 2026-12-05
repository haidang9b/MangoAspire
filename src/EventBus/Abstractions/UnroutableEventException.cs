namespace EventBus.Abstractions;

/// <summary>
/// The broker accepted the message but no queue was bound for its routing key (RabbitMQ
/// <c>basic.return</c>), typically because the consuming service has not started on this broker
/// yet. Not retried by the bus itself. The outbox keeps such a row Pending and retries it at its
/// longest retry delay without ever marking it Failed: the event is still wanted, its consumer is
/// just not there yet.
/// </summary>
public sealed class UnroutableEventException(string eventName, string exchange, Exception? innerException = null)
    : Exception($"Event {eventName} was not routed to any queue on exchange {exchange}: no consumer has bound a queue for it yet.", innerException)
{
    public string EventName { get; } = eventName;

    public string Exchange { get; } = exchange;
}
