using Mango.Infrastructure.Extensions;
using Orders.API.Features.Orders;

namespace Orders.API.IntegrationHandlers;

public class CompleteOrderCommandHandler(
    ISender mediator,
    ILogger<CompleteOrderCommandHandler> logger
) : IIntegrationEventHandler<CompleteOrderCommand>
{
    public async Task HandleAsync(CompleteOrderCommand @event, CancellationToken cancellationToken)
    {
        logger.LogInformation("Handling CompleteOrderCommand: {OrderId}", @event.OrderId);

        var result = await mediator.SendAsync(new CompleteOrder.Command
        {
            Id = @event.OrderId,
            CorrelationId = @event.CorrelationId,
            OrderId = @event.OrderId
        }, cancellationToken);
        result.ThrowIfInvalid();
    }
}
