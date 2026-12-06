using Mango.Orchestrators.IntegrationHandlers;
using Microsoft.Extensions.Logging;

namespace Mango.Orchestrators.Tests.IntegrationHandlers;

/// <summary>
/// REFACTOR-CONFIG-001: every orchestrator event handler passes the consumer's token to the saga
/// orchestrator, which passes it on to the repository and the outbox.
/// </summary>
public class IntegrationHandlerTokenTests
{
    private readonly Mock<ICheckoutSagaOrchestrator> _orchestrator = new();

    public static TheoryData<string> Handlers =>
    [
        nameof(CartCheckedOutEventHandler),
        nameof(OrderCreatedEventHandler),
        nameof(StockReservedEventHandler),
        nameof(StockReservationFailedEventHandler),
        nameof(PaymentSucceededEventHandler),
        nameof(PaymentFailedEventHandler),
        nameof(OrderCompletedEventHandler),
    ];

    [Theory]
    [MemberData(nameof(Handlers))]
    public async Task HandleAsync_When_GivenTheConsumerToken_Then_PassesItToTheOrchestrator(string handlerName)
    {
        // Arrange
        using var consumerStopping = new CancellationTokenSource();
        var token = consumerStopping.Token;
        var correlationId = Guid.NewGuid();
        var orderId = Guid.NewGuid();

        // Act & Assert
        switch (handlerName)
        {
            case nameof(CartCheckedOutEventHandler):
                await new CartCheckedOutEventHandler(_orchestrator.Object, Logger<CartCheckedOutEventHandler>())
                    .HandleAsync(new CartCheckedOutEvent
                    {
                        CartId = Guid.NewGuid(),
                        UserId = "u",
                        CouponCode = string.Empty,
                        FirstName = "Ada",
                        LastName = "Lovelace",
                        Email = "ada@example.com"
                    }, token);
                _orchestrator.Verify(o => o.StartAsync(It.IsAny<CartCheckedOutEvent>(), token), Times.Once);
                break;
            case nameof(OrderCreatedEventHandler):
                await new OrderCreatedEventHandler(_orchestrator.Object, Logger<OrderCreatedEventHandler>())
                    .HandleAsync(new OrderCreatedEvent(correlationId, orderId), token);
                _orchestrator.Verify(o => o.OnOrderCreatedAsync(It.IsAny<OrderCreatedEvent>(), token), Times.Once);
                break;
            case nameof(StockReservedEventHandler):
                await new StockReservedEventHandler(_orchestrator.Object, Logger<StockReservedEventHandler>())
                    .HandleAsync(new StockReservedEvent(correlationId, orderId), token);
                _orchestrator.Verify(o => o.OnStockReservedAsync(It.IsAny<StockReservedEvent>(), token), Times.Once);
                break;
            case nameof(StockReservationFailedEventHandler):
                await new StockReservationFailedEventHandler(_orchestrator.Object, Logger<StockReservationFailedEventHandler>())
                    .HandleAsync(new StockReservationFailedEvent(correlationId, orderId, "Out of stock"), token);
                _orchestrator.Verify(o => o.OnStockFailedAsync(It.IsAny<StockReservationFailedEvent>(), token), Times.Once);
                break;
            case nameof(PaymentSucceededEventHandler):
                await new PaymentSucceededEventHandler(_orchestrator.Object, Logger<PaymentSucceededEventHandler>())
                    .HandleAsync(new PaymentSucceededEvent(correlationId), token);
                _orchestrator.Verify(o => o.OnPaymentSucceededAsync(It.IsAny<PaymentSucceededEvent>(), token), Times.Once);
                break;
            case nameof(PaymentFailedEventHandler):
                await new PaymentFailedEventHandler(_orchestrator.Object, Logger<PaymentFailedEventHandler>())
                    .HandleAsync(new PaymentFailedEvent(correlationId, "Card declined"), token);
                _orchestrator.Verify(o => o.OnPaymentFailedAsync(It.IsAny<PaymentFailedEvent>(), token), Times.Once);
                break;
            case nameof(OrderCompletedEventHandler):
                await new OrderCompletedEventHandler(_orchestrator.Object, Logger<OrderCompletedEventHandler>())
                    .HandleAsync(new OrderCompletedEvent(correlationId, orderId), token);
                _orchestrator.Verify(o => o.OnOrderCompletedAsync(It.IsAny<OrderCompletedEvent>(), token), Times.Once);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(handlerName), handlerName, null);
        }
    }

    private static ILogger<T> Logger<T>() => NullLogger<T>.Instance;
}
