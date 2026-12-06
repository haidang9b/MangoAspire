namespace Mango.Orchestrators.IntegrationHandlers;

public class OrderCompletedEventHandler(
    ICheckoutSagaOrchestrator orchestrator,
    ILogger<OrderCompletedEventHandler> logger
) : IIntegrationEventHandler<OrderCompletedEvent>
{
    public async Task HandleAsync(OrderCompletedEvent @event, CancellationToken cancellationToken)
    {
        logger.LogInformation("Handling OrderCompletedEvent: {OrderId}", @event.OrderId);
        await orchestrator.OnOrderCompletedAsync(@event, cancellationToken);
    }
}
