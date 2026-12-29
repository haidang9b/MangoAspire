using Coupons.API.Features.Coupons;
using EventBus.Abstractions;
using Mango.Events.Orders;
using Mango.Infrastructure.Extensions;

namespace Coupons.API.IntegrationHandlers;

/// <summary>
/// Orders.API cancels the order whenever a checkout saga fails (stock or payment), so a cancellation
/// is the signal to give the checkout's coupon use back.
/// </summary>
public class OrderCancelledEventHandler(
    ISender mediator,
    ILogger<OrderCancelledEventHandler> logger
) : IIntegrationEventHandler<OrderCancelledEvent>
{
    public async Task HandleAsync(OrderCancelledEvent @event, CancellationToken cancellationToken)
    {
        // Orders created before BUG-COUPON-001 carry no cart id, and their checkouts counted no use;
        // an order without a coupon has nothing to give back. Neither is an error.
        if (@event.CartId is not { } cartId || cartId == Guid.Empty || string.IsNullOrEmpty(@event.CouponCode))
        {
            logger.LogDebug("Order {OrderId} was cancelled with no coupon use to give back", @event.OrderId);
            return;
        }

        logger.LogInformation("Order {OrderId} was cancelled; giving back its use of coupon {CouponCode}",
            @event.OrderId, @event.CouponCode);

        var result = await mediator.SendAsync(new ReleaseCouponRedemption.Command
        {
            Id = @event.Id,
            CartId = cartId,
            CouponCode = @event.CouponCode
        }, cancellationToken);
        result.ThrowIfInvalid();
    }
}
