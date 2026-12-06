using EventBus.RabbitMQ;
using Mango.Core.Hosting;
using Mango.Orchestrators.IntegrationHandlers;

namespace Mango.Orchestrators.Extensions;

public static class IntegrationEventsExtensions
{
    extension(IHostApplicationBuilder builder)
    {
        /// <summary>
        /// Connects to the event bus and subscribes the checkout saga's integration event handlers.
        /// </summary>
        public IHostApplicationBuilder AddIntegrationEvents()
        {
            builder.AddRabbitMQEventBus(ResourceNames.EventBus)
                .AddSubscription<CartCheckedOutEvent, CartCheckedOutEventHandler>("carts.events")
                .AddSubscription<OrderCreatedEvent, OrderCreatedEventHandler>("orders.events")
                .AddSubscription<OrderCompletedEvent, OrderCompletedEventHandler>("orders.events")
                .AddSubscription<StockReservedEvent, StockReservedEventHandler>("catalog.events")
                .AddSubscription<StockReservationFailedEvent, StockReservationFailedEventHandler>("catalog.events")
                .AddSubscription<PaymentSucceededEvent, PaymentSucceededEventHandler>("payments.events")
                .AddSubscription<PaymentFailedEvent, PaymentFailedEventHandler>("payments.events");

            return builder;
        }
    }
}
