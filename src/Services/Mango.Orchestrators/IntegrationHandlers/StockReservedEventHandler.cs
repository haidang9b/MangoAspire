namespace Mango.Orchestrators.IntegrationHandlers;

public class StockReservedEventHandler(
    ICheckoutSagaOrchestrator orchestrator,
    ILogger<StockReservedEventHandler> logger
) : IIntegrationEventHandler<StockReservedEvent>
{
    public async Task HandleAsync(StockReservedEvent @event, CancellationToken cancellationToken)
    {
        logger.LogInformation("Handling StockReservedEvent: {CorrelationId}", @event.CorrelationId);
        await orchestrator.OnStockReservedAsync(@event, cancellationToken);
    }
}
