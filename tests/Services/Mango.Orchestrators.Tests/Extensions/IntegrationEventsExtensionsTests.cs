using EventBus.RabbitMQ;
using Mango.Orchestrators.Extensions;
using Mango.Orchestrators.IntegrationHandlers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Mango.Orchestrators.Tests.Extensions;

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
            ("carts.events", typeof(CartCheckedOutEvent)),
            ("orders.events", typeof(OrderCreatedEvent)),
            ("orders.events", typeof(OrderCompletedEvent)),
            ("catalog.events", typeof(StockReservedEvent)),
            ("catalog.events", typeof(StockReservationFailedEvent)),
            ("payments.events", typeof(PaymentSucceededEvent)),
            ("payments.events", typeof(PaymentFailedEvent))
        ]);
        builder.Services
            .Where(d => d.IsKeyedService && d.ServiceType == typeof(IIntegrationEventHandler))
            .Select(d => (d.ServiceKey, d.KeyedImplementationType))
            .ShouldBe(
            [
                (typeof(CartCheckedOutEvent), typeof(CartCheckedOutEventHandler)),
                (typeof(OrderCreatedEvent), typeof(OrderCreatedEventHandler)),
                (typeof(OrderCompletedEvent), typeof(OrderCompletedEventHandler)),
                (typeof(StockReservedEvent), typeof(StockReservedEventHandler)),
                (typeof(StockReservationFailedEvent), typeof(StockReservationFailedEventHandler)),
                (typeof(PaymentSucceededEvent), typeof(PaymentSucceededEventHandler)),
                (typeof(PaymentFailedEvent), typeof(PaymentFailedEventHandler))
            ]);
    }
}
