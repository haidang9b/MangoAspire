using Orders.API.Entities;

namespace Orders.API.Tests.Features.Orders;

public class CancelOrderTests
{
    private readonly OrdersDbContext _dbContext;
    private readonly Mock<IOutbox> _outboxMock;

    public CancelOrderTests()
    {
        var options = new DbContextOptionsBuilder<OrdersDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _dbContext = new OrdersDbContext(options);
        _outboxMock = new Mock<IOutbox>();
    }

    [Fact]
    public async Task HandleAsync_When_OrderExists_Then_UpdatesStatusToCancelledAndPublishesEvent()
    {
        // Arrange
        var orderId = Guid.NewGuid();
        var correlationId = Guid.NewGuid();
        var order = new OrderHeader
        {
            Id = orderId,
            UserId = "user1",
            Status = Enums.OrderStatus.Cancelled,
            OrderTotal = 100,
            FirstName = "F",
            LastName = "L",
            Email = "E",
            Phone = "P",
            CardLast4 = "1234",
            CouponCode = "DISCOUNT10",
            OrderDetails = new List<OrderDetails>()
        };
        _dbContext.OrderHeaders.Add(order);
        await _dbContext.SaveChangesAsync();

        var handler = new CancelOrder.Handler(_dbContext, _outboxMock.Object);
        var command = new CancelOrder.Command { OrderId = orderId, CorrelationId = correlationId };

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        result.Data.ShouldBeTrue();
        var updatedOrder = await _dbContext.OrderHeaders.FindAsync(orderId);
        updatedOrder!.Status.ShouldBe(Enums.OrderStatus.Cancelled);

        _outboxMock.Verify(x => x.EnqueueAsync(It.Is<OrderCancelledEvent>(e => e.OrderId == orderId && e.CorrelationId == correlationId), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("DISCOUNT10", true)]
    [InlineData("", false)]
    public async Task HandleAsync_When_OrderCancelled_Then_EventCarriesCartIdAndCouponCode(string couponCode, bool hasCartId)
    {
        // Arrange - Coupons.API gives the checkout's coupon use back from these two fields. Orders
        // from before BUG-COUPON-001 have no cart id.
        var orderId = Guid.NewGuid();
        Guid? cartId = hasCartId ? Guid.NewGuid() : null;
        _dbContext.OrderHeaders.Add(new OrderHeader
        {
            Id = orderId,
            UserId = "user1",
            CartId = cartId,
            Status = Enums.OrderStatus.Processing,
            OrderTotal = 100,
            FirstName = "F",
            LastName = "L",
            Email = "E",
            CouponCode = couponCode,
            OrderDetails = new List<OrderDetails>()
        });
        await _dbContext.SaveChangesAsync();

        var handler = new CancelOrder.Handler(_dbContext, _outboxMock.Object);
        var command = new CancelOrder.Command { OrderId = orderId, CorrelationId = Guid.NewGuid() };

        // Act
        await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        _outboxMock.Verify(x => x.EnqueueAsync(It.Is<OrderCancelledEvent>(e =>
            e.OrderId == orderId && e.CartId == cartId && e.CouponCode == couponCode), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task HandleAsync_When_OrderDoesNotExist_Then_ReturnsError()
    {
        // Arrange
        var handler = new CancelOrder.Handler(_dbContext, _outboxMock.Object);
        var command = new CancelOrder.Command { OrderId = Guid.NewGuid(), CorrelationId = Guid.NewGuid() };

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        result.IsError.ShouldBeTrue();
        result.ErrorMessage.ShouldContain("not found");
    }

    [Fact]
    public async Task HandleAsync_When_OrderCancelled_Then_SavesEventWithTheCancellation()
    {
        // Arrange - the real outbox over the context the handler saves.
        var orderId = Guid.NewGuid();
        var correlationId = Guid.NewGuid();
        _dbContext.OrderHeaders.Add(new OrderHeader
        {
            Id = orderId,
            UserId = "user1",
            Status = Enums.OrderStatus.Processing,
            FirstName = "F",
            LastName = "L",
            Email = "E",
            CardLast4 = "1234",
            CouponCode = ""
        });
        await _dbContext.SaveChangesAsync();

        var handler = new CancelOrder.Handler(_dbContext, new DbContextOutbox(_dbContext));

        // Act
        await handler.HandleAsync(new CancelOrder.Command { OrderId = orderId, CorrelationId = correlationId }, CancellationToken.None);

        // Assert - queried from the store, so both rows were written by the handler's save.
        (await _dbContext.OrderHeaders.AsNoTracking().SingleAsync()).Status.ShouldBe(Enums.OrderStatus.Cancelled);
        var row = await _dbContext.Set<OutboxMessage>().AsNoTracking().SingleAsync();
        var cancelled = row.Deserialize().ShouldBeOfType<OrderCancelledEvent>();
        cancelled.Id.ShouldBe(row.Id);
        cancelled.OrderId.ShouldBe(orderId);
        cancelled.CorrelationId.ShouldBe(correlationId);
    }
}
