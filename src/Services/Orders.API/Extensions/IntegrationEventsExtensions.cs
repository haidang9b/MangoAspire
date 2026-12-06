using EventBus.RabbitMQ;
using Mango.Core.Hosting;
using Orders.API.IntegrationHandlers;

namespace Orders.API.Extensions;

public static class IntegrationEventsExtensions
{
    /// <summary>
    /// Connects to the event bus and subscribes this service's integration event handlers.
    /// </summary>
    public static IHostApplicationBuilder AddIntegrationEvents(this IHostApplicationBuilder builder)
    {
        builder.AddRabbitMQEventBus(ResourceNames.EventBus)
            .AddSubscription<CancelOrderCommand, CancelOrderCommandHandler>("orders-domain.events")
            .AddSubscription<CompleteOrderCommand, CompleteOrderCommandHandler>("orders-domain.events")
            .AddSubscription<CreateOrderCommand, CreateOrderCommandHandler>("orders-domain.events");

        return builder;
    }
}
