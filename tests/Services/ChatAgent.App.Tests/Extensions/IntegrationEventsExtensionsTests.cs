using ChatAgent.App.Cdc;
using ChatAgent.App.Extensions;
using ChatAgent.App.IntegrationHandlers;
using EventBus.Abstractions;
using EventBus.RabbitMQ;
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
    public void AddIntegrationEvents_When_Registered_Then_SubscribesTheSameEventsAsBefore()
    {
        // Arrange
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration["ConnectionStrings:eventbus"] = "amqp://guest:guest@localhost:5672";

        // Act
        builder.AddIntegrationEvents();
        using var provider = builder.Services.BuildServiceProvider();

        // Assert
        provider.GetRequiredService<IOptions<StreamSubscriptionInfo>>().Value.EventTypes.ShouldBe(
        [
            ("mango.cdc.stream", typeof(ProductCdcEvent)),
            ("mango.cdc.stream", typeof(CatalogTypeCdcEvent))
        ]);
        provider.GetRequiredService<IOptions<RabbitMQInfo>>().Value.EventTypes.ShouldBeEmpty();
        builder.Services
            .Where(d => d.IsKeyedService && d.ServiceType == typeof(IIntegrationEventHandler))
            .Select(d => (d.ServiceKey, d.KeyedImplementationType))
            .ShouldBe(
            [
                (typeof(ProductCdcEvent), typeof(ProductCdcEventHandler)),
                (typeof(CatalogTypeCdcEvent), typeof(CatalogTypeCdcEventHandler))
            ]);
    }
}
