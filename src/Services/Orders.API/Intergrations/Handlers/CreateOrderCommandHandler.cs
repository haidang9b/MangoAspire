using Orders.API.Features.Orders;

namespace Orders.API.Intergrations.Handlers;

public class CreateOrderCommandHandler(
    ISender mediator,
    ILogger<CreateOrderCommandHandler> logger
) : IIntegrationEventHandler<CreateOrderCommand>
{
    public async Task HandleAsync(CreateOrderCommand @event, CancellationToken cancellationToken)
    {
        logger.LogInformation("Handling CreateOrderCommand: {CorrelationId}", @event.CorrelationId);

        await mediator.SendAsync(new CreateOrder.Command
        {
            Id = @event.Id,
            CorrelationId = @event.CorrelationId,
            Event = @event.Event
        }, cancellationToken);
    }
}
