using ChatAgent.App.Data;
using ChatAgent.App.Data.Entities;
using ChatAgent.App.IntegrationHandlers;
using EventBus.RabbitMQ;
using Mango.Core.Hosting;
using Mango.Events.Catalog;
using Mango.Events.Settings;
using Mango.Infrastructure.Sync;

namespace ChatAgent.App.Extensions;

public static class IntegrationEventsExtensions
{
    /// <summary>
    /// Connects to the event bus and subscribes this service's integration event handlers.
    /// </summary>
    /// <remarks>
    /// Products and categories are replicated into the local read-model by the sync framework
    /// rather than fetched from Products.API on every chat turn. Products.API publishes
    /// <c>SyncEvent</c>s on catalog.events and answers the snapshot request this service sends each
    /// time it starts consuming, which is also what rebuilds a dropped database and its vector index.
    /// </remarks>
    public static IHostApplicationBuilder AddIntegrationEvents(this IHostApplicationBuilder builder)
    {
        builder.AddRabbitMQEventBus(ResourceNames.EventBus)
            .AddSync<ProductData, Product, Guid, ProductSyncMapper, ChatAgentDbContext>("catalog.events")
            .AddSync<CatalogTypeData, ProductCategory, int, CatalogTypeSyncMapper, ChatAgentDbContext>("catalog.events")
            .AddSync<SettingData, StoreSetting, string, StoreSettingSyncMapper, ChatAgentDbContext>("catalog.events");

        return builder;
    }
}
