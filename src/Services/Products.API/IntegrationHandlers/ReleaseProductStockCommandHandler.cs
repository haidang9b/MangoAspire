using Mango.Events.Orders;
using Mango.Infrastructure.Extensions;
using Products.API.Features.Products;

namespace Products.API.IntegrationHandlers;

public class ReleaseProductStockCommandHandler(
    ISender mediator,
    ILogger<ReleaseProductStockCommandHandler> logger
) : IIntegrationEventHandler<ReleaseProductStockCommand>
{
    public async Task HandleAsync(ReleaseProductStockCommand @event, CancellationToken cancellationToken)
    {
        logger.LogInformation("Handling ReleaseProductStockCommand: {CorrelationId}", @event.CorrelationId);

        var result = await mediator.SendAsync(new ReleaseProductStock.Command
        {
            Id = @event.Id,
            CorrelationId = @event.CorrelationId,
            Items = @event.Items.Select(i => new ReleaseProductStock.Command.StockItem(i.ProductId, i.Quantity))
        }, cancellationToken);
        result.ThrowIfInvalid();
    }
}
