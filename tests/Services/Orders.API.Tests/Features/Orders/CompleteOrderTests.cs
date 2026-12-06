using Orders.API.Entities;

namespace Orders.API.Tests.Features.Orders;

public class CompleteOrderTests
{
    private readonly OrdersDbContext _dbContext;
    private readonly Mock<IOutbox> _outboxMock = new();
    private readonly ILogger<CompleteOrder.Handler> _logger = NullLogger<CompleteOrder.Handler>.Instance;

    public CompleteOrderTests()
    {
        var options = new DbContextOptionsBuilder<OrdersDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _dbContext = new OrdersDbContext(options);
    }

    [Fact]
    public async Task HandleAsync_When_OrderExists_Then_UpdatesStatusToCompleted()
    {
        // Arrange
        var orderId = await SeedOrderAsync();

        var handler = new CompleteOrder.Handler(_dbContext, _outboxMock.Object, _logger);
        var command = new CompleteOrder.Command
        {
            CorrelationId = Guid.NewGuid(),
            OrderId = orderId
        };

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        result.Data.ShouldBeTrue();
        var updatedOrder = await _dbContext.OrderHeaders.FindAsync(orderId);
        updatedOrder!.Status.ShouldBe(Enums.OrderStatus.Completed);
    }

    [Fact]
    public async Task HandleAsync_When_OrderCompleted_Then_SavesOrderCompletedEventWithTheCompletion()
    {
        // Arrange - the real outbox over the context the handler saves: the saga marks the checkout
        // Completed only when this event arrives (REL-SAGA-002).
        var orderId = await SeedOrderAsync();
        var correlationId = Guid.NewGuid();
        var handler = new CompleteOrder.Handler(_dbContext, new DbContextOutbox(_dbContext), _logger);

        // Act
        await handler.HandleAsync(new CompleteOrder.Command { OrderId = orderId, CorrelationId = correlationId }, CancellationToken.None);

        // Assert - queried from the store, so both rows were written by the handler's one save.
        (await _dbContext.OrderHeaders.AsNoTracking().SingleAsync()).Status.ShouldBe(Enums.OrderStatus.Completed);
        var row = await _dbContext.Set<OutboxMessage>().AsNoTracking().SingleAsync();
        var completed = row.Deserialize().ShouldBeOfType<OrderCompletedEvent>();
        completed.OrderId.ShouldBe(orderId);
        completed.CorrelationId.ShouldBe(correlationId);
    }

    [Fact]
    public async Task HandleAsync_When_OrderDoesNotExist_Then_EnqueuesNoEvent()
    {
        // Arrange
        var handler = new CompleteOrder.Handler(_dbContext, _outboxMock.Object, _logger);

        // Act
        var result = await handler.HandleAsync(
            new CompleteOrder.Command { OrderId = Guid.NewGuid(), CorrelationId = Guid.NewGuid() }, CancellationToken.None);

        // Assert
        result.IsError.ShouldBeTrue();
        _outboxMock.Invocations.ShouldBeEmpty();
    }

    private async Task<Guid> SeedOrderAsync()
    {
        var orderId = Guid.NewGuid();
        _dbContext.OrderHeaders.Add(new OrderHeader
        {
            Id = orderId,
            UserId = "user1",
            Status = Enums.OrderStatus.Processing,
            OrderTotal = 100,
            FirstName = "F",
            LastName = "L",
            Email = "E",
            Phone = "P",
            CardLast4 = "1234",
            CouponCode = "DISCOUNT10",
            OrderDetails = new List<OrderDetails>()
        });
        await _dbContext.SaveChangesAsync();
        return orderId;
    }
}
