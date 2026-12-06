using EventBus.Events;

namespace EventBus.Abstractions;

/// <summary>Handles one integration event type delivered by the event bus.</summary>
/// <remarks>
/// The consumer passes its stopping token. A handler cancelled because the service is stopping
/// leaves its message for redelivery, so handlers pass the token on and stay idempotent.
/// </remarks>
public interface IIntegrationEventHandler<in TIntegrationEvent> : IIntegrationEventHandler
    where TIntegrationEvent : IntegrationEvent
{
    Task HandleAsync(TIntegrationEvent @event, CancellationToken cancellationToken);

    Task IIntegrationEventHandler.HandleAsync(IntegrationEvent @event, CancellationToken cancellationToken)
        => HandleAsync((TIntegrationEvent)@event, cancellationToken);
}

public interface IIntegrationEventHandler
{
    Task HandleAsync(IntegrationEvent @event, CancellationToken cancellationToken);
}
