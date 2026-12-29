using Mango.Events.Orders;
using Mango.Infrastructure.Extensions;
using ShoppingCart.API.Features.Carts;

namespace ShoppingCart.API.IntegrationHandlers;

/// <summary>The checkout saga failed or timed out: restore the cart that checkout deleted.</summary>
public class CheckoutFailedEventHandler(
    ISender mediator,
    ILogger<CheckoutFailedEventHandler> logger
) : IIntegrationEventHandler<CheckoutFailedEvent>
{
    public async Task HandleAsync(CheckoutFailedEvent @event, CancellationToken cancellationToken)
    {
        logger.LogInformation("Handling CheckoutFailedEvent for checkout {CorrelationId}: {Reason}",
            @event.CorrelationId, @event.Reason);

        var result = await mediator.SendAsync(new RestoreCart.Command
        {
            Id = @event.Id,
            CorrelationId = @event.CorrelationId,
            UserId = @event.UserId,
            CouponCode = @event.CouponCode,
            CheckedOutAt = @event.CheckedOutAt,
            Lines = @event.Items.Select(item => new RestoreCart.Command.Line(item.ProductId, item.Count)).ToList()
        }, cancellationToken);
        result.ThrowIfInvalid();
    }
}
