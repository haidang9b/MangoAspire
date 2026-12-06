using Mediator.Abstractions;
using Products.API.IntegrationHandlers;

namespace Products.API.Tests.IntegrationHandlers;

/// <summary>
/// REFACTOR-CONFIG-001: the stock command handlers pass the consumer's token to the mediator, so a
/// shutdown cancels the reservation in progress (its transaction rolls back and the message is
/// redelivered).
/// </summary>
public class StockCommandHandlerTokenTests
{
    private readonly Mock<ISender> _sender = new();

    [Fact]
    public async Task HandleAsync_When_ReserveProductStockCommandArrives_Then_PassesTheConsumerTokenToTheMediator()
    {
        // Arrange
        using var consumerStopping = new CancellationTokenSource();
        var handler = new ReserveProductStockCommandHandler(_sender.Object, NullLogger<ReserveProductStockCommandHandler>.Instance);

        // Act
        await handler.HandleAsync(new ReserveProductStockCommand { CorrelationId = Guid.NewGuid() }, consumerStopping.Token);

        // Assert
        _sender.Verify(s => s.SendAsync(It.IsAny<ReserveProductStock.Command>(), consumerStopping.Token), Times.Once);
    }

    [Fact]
    public async Task HandleAsync_When_ReleaseProductStockCommandArrives_Then_PassesTheConsumerTokenToTheMediator()
    {
        // Arrange
        using var consumerStopping = new CancellationTokenSource();
        var handler = new ReleaseProductStockCommandHandler(_sender.Object, NullLogger<ReleaseProductStockCommandHandler>.Instance);

        // Act
        await handler.HandleAsync(new ReleaseProductStockCommand { CorrelationId = Guid.NewGuid() }, consumerStopping.Token);

        // Assert
        _sender.Verify(s => s.SendAsync(It.IsAny<ReleaseProductStock.Command>(), consumerStopping.Token), Times.Once);
    }
}
