using ChatAgent.App.Data;
using ChatAgent.App.Data.Entities;
using ChatAgent.App.Extensions;
using ChatAgent.App.IntegrationHandlers;
using EventBus.Abstractions;
using EventBus.Events;
using EventBus.RabbitMQ;
using Mango.Events.Catalog;
using Mango.Events.Settings;
using Mango.Infrastructure.Sync;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Shouldly;

namespace ChatAgent.App.Tests.Extensions;

/// <summary>
/// REFACTOR-VSA-001: the event-bus subscriptions moved from Program.cs into
/// <c>AddIntegrationEvents</c>; a handler left out would silently stop consuming.
/// </summary>
public class IntegrationEventsExtensionsTests
{
    [Fact]
    public void AddIntegrationEvents_When_Built_Then_SyncSubscriptionsRegistered()
    {
        // Arrange
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration["ConnectionStrings:eventbus"] = "amqp://guest:guest@localhost:5672";

        // Act
        builder.AddIntegrationEvents();
        using var provider = builder.Services.BuildServiceProvider();

        // Assert
        provider.GetRequiredService<IOptions<RabbitMQInfo>>().Value.EventTypes.ShouldBe(
        [
            ("catalog.events", typeof(SyncEvent<ProductData>)),
            ("catalog.events", typeof(SyncEvent<CatalogTypeData>)),
            ("catalog.events", typeof(SyncEvent<SettingData>))
        ]);
        builder.Services
            .Where(d => d.IsKeyedService && d.ServiceType == typeof(IIntegrationEventHandler))
            .Select(d => (d.ServiceKey, d.KeyedImplementationType))
            .ShouldBe(
            [
                (typeof(SyncEvent<ProductData>), typeof(SyncEventHandler<ProductData, Product, Guid, ProductSyncMapper, ChatAgentDbContext>)),
                (typeof(SyncEvent<CatalogTypeData>), typeof(SyncEventHandler<CatalogTypeData, ProductCategory, int, CatalogTypeSyncMapper, ChatAgentDbContext>)),
                (typeof(SyncEvent<SettingData>), typeof(SyncEventHandler<SettingData, StoreSetting, string, StoreSettingSyncMapper, ChatAgentDbContext>))
            ]);
        builder.Services.Any(d => d.ServiceType == typeof(StoreSettingSyncMapper)).ShouldBeTrue();
        builder.Services.Any(d => d.ServiceType == typeof(ProductSyncMapper)).ShouldBeTrue();
        builder.Services.Any(d => d.ServiceType == typeof(CatalogTypeSyncMapper)).ShouldBeTrue();

        // Catalog types change only through migrations, so the start-up snapshot is how they arrive.
        provider.GetRequiredService<IOptions<SyncSnapshotRequestOptions>>().Value.DataTypes
            .ShouldBe([nameof(ProductData), nameof(CatalogTypeData), nameof(SettingData)]);
    }
}
