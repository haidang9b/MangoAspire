using EventBus.RabbitMQ;
using Mango.Core.Hosting;
using Mango.Events.Orders;
using Mango.Infrastructure.Sync;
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
            .AddSubscription<ReserveProductStockCommand, ReserveProductStockCommandHandler>("orders-domain.events")
            // ShoppingCart.API and ChatAgent.App replicate products and catalog types, and ask for a
            // snapshot of them on every start.
            .AddSyncSource<ProductDbContext>("carts.events", "chatagent.events");

        return builder;
    }
}
