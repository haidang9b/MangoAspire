using EventBus.RabbitMQ;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using EventBus.Events;
using Mango.Events.Catalog;
using Mango.Infrastructure.Sync;
using ShoppingCart.API.Extensions;
using ShoppingCart.API.IntegrationHandlers;

namespace ShoppingCart.API.Tests.Extensions;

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
            ("orders-domain.events", typeof(CheckoutFailedEvent))
        ]);
        builder.Services
            .Where(d => d.IsKeyedService && d.ServiceType == typeof(IIntegrationEventHandler))
            .Select(d => (d.ServiceKey, d.KeyedImplementationType))
            .ShouldBe(
            [
                (typeof(SyncEvent<ProductData>), typeof(SyncEventHandler<ProductData, Product, Guid, ProductSyncMapper, ShoppingCartDbContext>)),
                (typeof(CheckoutFailedEvent), typeof(CheckoutFailedEventHandler))
            ]);
        builder.Services.Any(d => d.ServiceType == typeof(ProductSyncMapper)).ShouldBeTrue();
    }
}
