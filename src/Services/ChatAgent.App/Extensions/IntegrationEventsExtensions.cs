using ChatAgent.App.Cdc;
using ChatAgent.App.IntegrationHandlers;
using EventBus.RabbitMQ;
using Mango.Core.Hosting;

namespace ChatAgent.App.Extensions;

public static class IntegrationEventsExtensions
{
    /// <summary>
    /// Connects to the event bus and subscribes this service's integration event handlers.
    /// </summary>
    /// <remarks>
    /// Products and categories are replicated into the local read-model from Debezium change
    /// records rather than fetched from Products.API on every chat turn.
    /// <para>
    /// Read from the mango.cdc.stream log, not a classic queue: the log is retained and ordered,
    /// so this service reads it from its own stored offset and — with no stored offset — replays
    /// it from the beginning to rebuild the mirror and its vector index. That is what lets the
    /// database be dropped, or a brand-new consumer be introduced, without losing history.
    /// </para>
    /// </remarks>
    public static IHostApplicationBuilder AddIntegrationEvents(this IHostApplicationBuilder builder)
    {
        builder.AddRabbitMQEventBus(ResourceNames.EventBus)
            .AddStreamSubscription<ProductCdcEvent, ProductCdcEventHandler>("mango.cdc.stream")
            .AddStreamSubscription<CatalogTypeCdcEvent, CatalogTypeCdcEventHandler>("mango.cdc.stream");

        return builder;
    }
}
