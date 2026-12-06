using Coupons.API.IntegrationHandlers;
using EventBus.RabbitMQ;
using Mango.Core.Hosting;
using Mango.Events.Orders;

namespace Coupons.API.Extensions;

public static class IntegrationEventsExtensions
{
    /// <summary>
    /// Connects to the event bus and subscribes this service's integration event handlers.
    /// </summary>
    public static IHostApplicationBuilder AddIntegrationEvents(this IHostApplicationBuilder builder)
    {
        // A cancelled order gives its checkout's coupon use back (BUG-COUPON-001).
        builder.AddRabbitMQEventBus(ResourceNames.EventBus)
            .AddSubscription<OrderCancelledEvent, OrderCancelledEventHandler>("orders.events");

        return builder;
    }
}
