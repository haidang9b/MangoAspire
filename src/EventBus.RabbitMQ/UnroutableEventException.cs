namespace EventBus.RabbitMQ;

/// <summary>
/// The broker accepted the message but no queue was bound for its routing key (<c>basic.return</c>),
/// typically because the consuming service has not started on this broker yet. Not retried by the
/// bus itself; the outbox retries it with backoff.
/// </summary>
public sealed class UnroutableEventException(string eventName, string exchange, Exception innerException)
    : Exception($"Event {eventName} was not routed to any queue on exchange {exchange}: no consumer has bound a queue for it yet.", innerException)
{
    public string EventName { get; } = eventName;

    public string Exchange { get; } = exchange;
}
