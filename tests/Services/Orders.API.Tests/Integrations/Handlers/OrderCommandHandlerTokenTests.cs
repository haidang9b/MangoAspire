using Mediator.Abstractions;
using Orders.API.Intergrations.Handlers;

namespace Orders.API.Tests.Integrations.Handlers;

/// <summary>
/// REFACTOR-CONFIG-001: each Orders command handler passes the consumer's token to the mediator, so a
/// shutdown cancels the command in progress (its transaction rolls back and the message is redelivered).
/// </summary>
public class OrderCommandHandlerTokenTests
{
    private readonly Mock<ISender> _sender = new();

    [Fact]
    public async Task HandleAsync_When_CreateOrderCommandArrives_Then_PassesTheConsumerTokenToTheMediator()
    {
        // Arrange
        using var consumerStopping = new CancellationTokenSource();
        var handler = new CreateOrderCommandHandler(_sender.Object, NullLogger<CreateOrderCommandHandler>.Instance);
        var checkedOut = new CartCheckedOutEvent
        {
            UserId = "user-1",
            CouponCode = string.Empty,
            FirstName = "Ada",
            LastName = "Lovelace",
            Email = "ada@example.com"
        };

        // Act
        await handler.HandleAsync(new CreateOrderCommand(Guid.NewGuid(), Guid.NewGuid(), checkedOut), consumerStopping.Token);

        // Assert
        _sender.Verify(s => s.SendAsync(It.IsAny<CreateOrder.Command>(), consumerStopping.Token), Times.Once);
    }

    [Fact]
    public async Task HandleAsync_When_CancelOrderCommandArrives_Then_PassesTheConsumerTokenToTheMediator()
    {
        // Arrange
        using var consumerStopping = new CancellationTokenSource();
        var handler = new CancelOrderCommandHandler(_sender.Object, NullLogger<CancelOrderCommandHandler>.Instance);

        // Act
        await handler.HandleAsync(new CancelOrderCommand(Guid.NewGuid(), Guid.NewGuid(), "Out of stock"), consumerStopping.Token);

        // Assert
        _sender.Verify(s => s.SendAsync(It.IsAny<CancelOrder.Command>(), consumerStopping.Token), Times.Once);
    }

    [Fact]
    public async Task HandleAsync_When_CompleteOrderCommandArrives_Then_PassesTheConsumerTokenToTheMediator()
    {
        // Arrange
        using var consumerStopping = new CancellationTokenSource();
        var handler = new CompleteOrderCommandHandler(_sender.Object, NullLogger<CompleteOrderCommandHandler>.Instance);

        // Act
        await handler.HandleAsync(new CompleteOrderCommand(Guid.NewGuid(), Guid.NewGuid()), consumerStopping.Token);

        // Assert
        _sender.Verify(s => s.SendAsync(It.IsAny<CompleteOrder.Command>(), consumerStopping.Token), Times.Once);
    }
}
