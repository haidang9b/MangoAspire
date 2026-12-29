using Mango.Infrastructure.Extensions;
using Orders.API.Features.Orders;

namespace Orders.API.IntegrationHandlers;

public class CreateOrderCommandHandler(
    ISender mediator,
    ILogger<CreateOrderCommandHandler> logger
) : IIntegrationEventHandler<CreateOrderCommand>
{
    public async Task HandleAsync(CreateOrderCommand @event, CancellationToken cancellationToken)
    {
        logger.LogInformation("Handling CreateOrderCommand: {CorrelationId}", @event.CorrelationId);

        var result = await mediator.SendAsync(new CreateOrder.Command
        {
            Id = @event.Id,
            CorrelationId = @event.CorrelationId,
            Event = @event.Event
        }, cancellationToken);
        result.ThrowIfInvalid();
    }
}
