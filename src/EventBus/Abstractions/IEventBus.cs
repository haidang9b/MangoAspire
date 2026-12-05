namespace EventBus.Abstractions;

public interface IEventBus
{
    /// <summary>
    /// Publishes the event. Completes once the broker has accepted it; throws if it could not be
    /// delivered. <paramref name="cancellationToken"/> bounds the whole publish, retries included.
    /// </summary>
    Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default) where TEvent : class;
}
