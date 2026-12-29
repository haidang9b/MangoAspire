using Mango.Infrastructure.Extensions;
using Orders.API.Features.Orders;

namespace Orders.API.IntegrationHandlers;

public class CancelOrderCommandHandler(
    ISender mediator,
    ILogger<CancelOrderCommandHandler> logger
) : IIntegrationEventHandler<CancelOrderCommand>
{
    public async Task HandleAsync(CancelOrderCommand @event, CancellationToken cancellationToken)
    {
        logger.LogInformation("Handling CancelOrderCommand: {OrderId}", @event.OrderId);

        var result = await mediator.SendAsync(new CancelOrder.Command
        {
            Id = @event.Id,
            CorrelationId = @event.CorrelationId,
            OrderId = @event.OrderId,
            CancelReason = @event.Reason
        }, cancellationToken);
        result.ThrowIfInvalid();
    }
}
