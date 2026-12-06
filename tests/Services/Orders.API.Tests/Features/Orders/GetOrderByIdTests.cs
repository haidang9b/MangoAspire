using Orders.API.Entities;

namespace Orders.API.Tests.Features.Orders;

public class GetOrderByIdTests
{
    private readonly OrdersDbContext _dbContext;

    public GetOrderByIdTests()
    {
        var options = new DbContextOptionsBuilder<OrdersDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _dbContext = new OrdersDbContext(options);
    }

    [Fact]
    public async Task HandleAsync_When_OrderExists_Then_ReturnsOrder()
    {
        // Arrange
        var orderId = Guid.NewGuid();
        var userId = "user1";
        var order = new OrderHeader
        {
            Id = orderId,
            UserId = userId,
            Status = Enums.OrderStatus.Processing,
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

        var handler = new GetOrderById.Query.Handler(_dbContext);
        var query = new GetOrderById.Query
        {
            UserId = userId,
            OrderId = orderId,
        };

        // Act
        var result = await handler.HandleAsync(query, CancellationToken.None);

        // Assert
        result.ShouldNotBeNull();
        result.Data.ShouldNotBeNull();
        result.Data.Id.ShouldBe(orderId);
    }

    [Fact]
    public async Task HandleAsync_When_LineHasProductNameAndPrice_Then_ReturnsThem()
    {
        // Arrange
        var (orderId, userId) = await SeedOrderWithLineAsync("Mango Smoothie", 12.50m, count: 2);
        var handler = new GetOrderById.Query.Handler(_dbContext);

        // Act
        var result = await handler.HandleAsync(new GetOrderById.Query { UserId = userId, OrderId = orderId }, CancellationToken.None);

        // Assert
        var item = result.Data.ShouldNotBeNull().Items.ShouldHaveSingleItem();
        item.ProductName.ShouldBe("Mango Smoothie");
        item.Price.ShouldBe(12.50m);
        item.Count.ShouldBe(2);
    }

    [Fact]
    public async Task HandleAsync_When_LineWasStoredWithoutProductName_Then_ReturnsNullNameAndZeroPrice()
    {
        // Arrange - lines stored before BUG-ORDER-001 have neither. The API used to send the English
        // word "Unknown", which the SPA cannot translate; the clients now show their own placeholder.
        var (orderId, userId) = await SeedOrderWithLineAsync(productName: null, price: 0m, count: 1);
        var handler = new GetOrderById.Query.Handler(_dbContext);

        // Act
        var result = await handler.HandleAsync(new GetOrderById.Query { UserId = userId, OrderId = orderId }, CancellationToken.None);

        // Assert
        var item = result.Data.ShouldNotBeNull().Items.ShouldHaveSingleItem();
        item.ProductName.ShouldBeNull();
        item.Price.ShouldBe(0m);
        item.Count.ShouldBe(1);
    }

    private async Task<(Guid OrderId, string UserId)> SeedOrderWithLineAsync(string? productName, decimal price, int count)
    {
        var orderId = Guid.NewGuid();
        const string userId = "user1";
        _dbContext.OrderHeaders.Add(new OrderHeader
        {
            Id = orderId,
            UserId = userId,
            Status = Enums.OrderStatus.Processing,
            OrderTotal = price * count,
            FirstName = "F",
            LastName = "L",
            Email = "E",
            CouponCode = "",
            OrderDetails =
            [
                new OrderDetails { Id = Guid.NewGuid(), ProductId = Guid.NewGuid(), Count = count, ProductName = productName, Price = price }
            ]
        });
        await _dbContext.SaveChangesAsync();

        return (orderId, userId);
    }
}
