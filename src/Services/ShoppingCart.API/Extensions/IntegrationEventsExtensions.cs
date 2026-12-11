using EventBus.RabbitMQ;
using Mango.Core.Hosting;
using Mango.Events.Orders;
using Mango.Events.Catalog;
using Mango.Infrastructure.Sync;
using ShoppingCart.API.IntegrationHandlers;

namespace ShoppingCart.API.Extensions;

public static class IntegrationEventsExtensions
{
    extension(IHostApplicationBuilder builder)
    {
        /// <summary>
        /// Connects to the event bus and subscribes this service's integration event handlers.
        /// </summary>
        public IHostApplicationBuilder AddIntegrationEvents()
        {
            // The product read-model is replicated by the sync framework: Products.API publishes
            // SyncEvent<ProductData> on catalog.events and answers the snapshot request sent at start-up.
            builder.AddRabbitMQEventBus(ResourceNames.EventBus)
                .AddSync<ProductData, Product, Guid, ProductSyncMapper, ShoppingCartDbContext>("catalog.events")
                // The checkout saga failed or timed out: give the customer their cart back.
                .AddSubscription<CheckoutFailedEvent, CheckoutFailedEventHandler>("orders-domain.events");

            return builder;
        }
    }
}
