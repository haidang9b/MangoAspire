using EventBus.RabbitMQ;
using Mango.Core.Hosting;
using Payments.API.IntegrationHandlers;

namespace Payments.API.Extensions;

public static class IntegrationEventsExtensions
{
    /// <summary>
    /// Connects to the event bus and subscribes this service's integration event handlers.
    /// </summary>
    public static IHostApplicationBuilder AddIntegrationEvents(this IHostApplicationBuilder builder)
    {
        builder.AddRabbitMQEventBus(ResourceNames.EventBus)
            .AddSubscription<CreatePaymentCommand, CreatePaymentCommandHandler>("orders-domain.events");

        return builder;
    }
}
