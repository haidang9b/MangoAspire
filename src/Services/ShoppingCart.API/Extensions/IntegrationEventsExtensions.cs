using EventBus.RabbitMQ;
using Mango.Core.Hosting;
using Mango.Events.Orders;
using ShoppingCart.API.Cdc;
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
            // Read the product read-model from the mango.cdc.stream log rather than a classic queue, so
            // the mirror can be rebuilt by replaying history from a stored offset. See ChatAgent.App.
            builder.AddRabbitMQEventBus(ResourceNames.EventBus)
                .AddStreamSubscription<ProductCdcEvent, ProductCdcEventHandler>("mango.cdc.stream")
                // The checkout saga failed or timed out: give the customer their cart back.
                .AddSubscription<CheckoutFailedEvent, CheckoutFailedEventHandler>("orders-domain.events");

            return builder;
        }
    }
}
