using EventBus.RabbitMQ;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Payments.API.Extensions;
using Payments.API.IntegrationHandlers;

namespace Payments.API.Tests.Extensions;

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
        provider.GetRequiredService<IOptions<RabbitMQInfo>>().Value.EventTypes.ShouldBe(
        [
            ("orders-domain.events", typeof(CreatePaymentCommand))
        ]);
        builder.Services
            .Where(d => d.IsKeyedService && d.ServiceType == typeof(IIntegrationEventHandler))
            .Select(d => (d.ServiceKey, d.KeyedImplementationType))
            .ShouldBe(
            [
                (typeof(CreatePaymentCommand), typeof(CreatePaymentCommandHandler))
            ]);
    }
}
