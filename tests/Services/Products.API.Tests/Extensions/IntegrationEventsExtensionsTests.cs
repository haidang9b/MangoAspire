using EventBus.Events;
using EventBus.RabbitMQ;
using Mango.Infrastructure.Sync;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Products.API.Extensions;
using Products.API.IntegrationHandlers;

namespace Products.API.Tests.Extensions;

/// <summary>
/// REFACTOR-VSA-001: the event-bus subscriptions moved from Program.cs into
/// <c>AddIntegrationEvents</c>; a handler left out would silently stop consuming. REFACTOR-CDC-001
/// added the snapshot requests from the services that replicate the catalog.
/// </summary>
public class IntegrationEventsExtensionsTests
{
    [Fact]
    public void AddIntegrationEvents_When_Registered_Then_SubscribesStockCommandsAndSnapshotRequests()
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
            ("orders-domain.events", typeof(ReleaseProductStockCommand)),
            ("orders-domain.events", typeof(ReserveProductStockCommand)),
            ("carts.events", typeof(SyncSnapshotRequestedEvent)),
            ("chatagent.events", typeof(SyncSnapshotRequestedEvent))
        ]);
        builder.Services
            .Where(d => d.IsKeyedService && d.ServiceType == typeof(IIntegrationEventHandler))
            .Select(d => (d.ServiceKey, d.KeyedImplementationType))
            .ShouldBe(
            [
                (typeof(ReleaseProductStockCommand), typeof(ReleaseProductStockCommandHandler)),
                (typeof(ReserveProductStockCommand), typeof(ReserveProductStockCommandHandler)),
                (typeof(SyncSnapshotRequestedEvent), typeof(SyncSnapshotRequestedEventHandler<ProductDbContext>)),
                (typeof(SyncSnapshotRequestedEvent), typeof(SyncSnapshotRequestedEventHandler<ProductDbContext>))
            ]);
    }
}
