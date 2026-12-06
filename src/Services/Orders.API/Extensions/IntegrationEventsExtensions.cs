using EventBus.RabbitMQ;
using Orders.API.Intergrations.Handlers;

namespace Orders.API.Extensions;

public static class IntegrationEventsExtensions
{
    /// <summary>
    /// Connects to the event bus and subscribes this service's integration event handlers.
    /// </summary>
    public static IHostApplicationBuilder AddIntegrationEvents(this IHostApplicationBuilder builder)
    {
        builder.AddRabbitMQEventBus("eventbus")
            .AddSubscription<CancelOrderCommand, CancelOrderCommandHandler>("orders-domain.events")
            .AddSubscription<CompleteOrderCommand, CompleteOrderCommandHandler>("orders-domain.events")
            .AddSubscription<CreateOrderCommand, CreateOrderCommandHandler>("orders-domain.events");

        return builder;
    }
}
