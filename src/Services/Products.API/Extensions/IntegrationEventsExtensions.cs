using EventBus.RabbitMQ;
using Mango.Core.Hosting;
using Mango.Events.Orders;
using Products.API.IntegrationHandlers;

namespace Products.API.Extensions;

public static class IntegrationEventsExtensions
{
    /// <summary>
    /// Connects to the event bus and subscribes this service's integration event handlers.
    /// </summary>
    public static IHostApplicationBuilder AddIntegrationEvents(this IHostApplicationBuilder builder)
    {
        builder.AddRabbitMQEventBus(ResourceNames.EventBus)
            .AddSubscription<ReleaseProductStockCommand, ReleaseProductStockCommandHandler>("orders-domain.events")
            .AddSubscription<ReserveProductStockCommand, ReserveProductStockCommandHandler>("orders-domain.events");

        return builder;
    }
}
