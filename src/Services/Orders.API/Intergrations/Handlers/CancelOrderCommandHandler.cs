using Orders.API.Features.Orders;

namespace Orders.API.Intergrations.Handlers;

public class CancelOrderCommandHandler(
    ISender mediator,
    ILogger<CancelOrderCommandHandler> logger
) : IIntegrationEventHandler<CancelOrderCommand>
{
    public async Task HandleAsync(CancelOrderCommand @event, CancellationToken cancellationToken)
    {
        logger.LogInformation("Handling CancelOrderCommand: {OrderId}", @event.OrderId);

        await mediator.SendAsync(new CancelOrder.Command
        {
            Id = @event.Id,
            CorrelationId = @event.CorrelationId,
            OrderId = @event.OrderId,
            CancelReason = @event.Reason
        }, cancellationToken);
    }
}
