namespace Mango.Orchestrators.IntegrationHandlers;

public class CartCheckedOutEventHandler(
    ICheckoutSagaOrchestrator orchestrator,
    ILogger<CartCheckedOutEventHandler> logger
) : IIntegrationEventHandler<CartCheckedOutEvent>
{
    public async Task HandleAsync(CartCheckedOutEvent @event, CancellationToken cancellationToken)
    {
        logger.LogInformation("Handling CartCheckedOutEvent: {CartId}", @event.CartId);
        await orchestrator.StartAsync(@event, cancellationToken);
    }
}
