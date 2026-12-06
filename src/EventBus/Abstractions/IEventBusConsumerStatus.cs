namespace EventBus.Abstractions;

/// <summary>Whether this service's event-bus consumer is receiving messages, and since when.</summary>
public interface IEventBusConsumerStatus
{
    /// <summary>
    /// When the consumer last started receiving without a break (UTC); <see langword="null"/> while it
    /// is not consuming: still starting, failed to start, or its channel is closed. A closed channel
    /// resets it, so a consumer that comes back starts a new period.
    /// </summary>
    DateTimeOffset? ConsumingSince { get; }
}
