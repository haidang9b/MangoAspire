using Orders.API.Entities;

namespace Orders.API.Tests.Features.Orders;

public class CreateOrderTests
{
    private readonly Mock<IOutbox> _outboxMock;
    private readonly OrdersDbContext _dbContext;

    public CreateOrderTests()
    {
        _outboxMock = new Mock<IOutbox>();

        var options = new DbContextOptionsBuilder<OrdersDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _dbContext = new OrdersDbContext(options);
    }

    [Fact]
    public async Task HandleAsync_When_ValidCommand_Then_CreatesOrderAndPublishesEvent()
    {
        // Arrange
        var handler = new CreateOrder.Handler(_dbContext, _outboxMock.Object);
        var correlationId = Guid.NewGuid();

        var cartEvent = new CartCheckedOutEvent
        {
            UserId = "user-123",
            FirstName = "John",
            LastName = "Doe",
            Email = "john.doe@example.com",
            CartTotalItems = 2,
            OrderTotal = 100.50m,
            PaymentToken = "tok_test_0001",
            CardLast4 = "5678",
            CouponCode = "SAVE10",
            DiscountTotal = 10m,
            Phone = "1234567890",
            PickupDate = DateTime.Now.AddDays(1),
            CartDetails = new List<CartCheckedOutEvent.CartDetailsDto>
            {
                new CartCheckedOutEvent.CartDetailsDto { ProductId = Guid.NewGuid(), Count = 2 }
            }
        };

        var command = new CreateOrder.Command
        {
            CorrelationId = correlationId,
            Event = cartEvent
        };

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        result.ShouldNotBeNull();
        result.IsError.ShouldBeFalse();
        result.Data.ShouldNotBe(Guid.Empty);

        var savedOrder = await _dbContext.OrderHeaders.Include(x => x.OrderDetails).FirstOrDefaultAsync(x => x.Id == result.Data);
        savedOrder.ShouldNotBeNull();
        savedOrder.UserId.ShouldBe(cartEvent.UserId);
        savedOrder.OrderDetails.ShouldNotBeEmpty();
        savedOrder.OrderDetails.Count.ShouldBe(1);
        savedOrder.CardLast4.ShouldBe("5678");

        _outboxMock.Verify(x =>
            x.EnqueueAsync(It.Is<OrderCreatedEvent>(e => e.CorrelationId == correlationId && e.OrderId == result.Data), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task HandleAsync_When_EventCarriesCartId_Then_StoresItOnTheOrder()
    {
        // Arrange - the cart id goes back out on OrderCancelledEvent so Coupons.API can give the
        // failed checkout's coupon use back.
        var handler = new CreateOrder.Handler(_dbContext, _outboxMock.Object);
        var cartId = Guid.NewGuid();
        var command = new CreateOrder.Command
        {
            CorrelationId = Guid.NewGuid(),
            Event = new CartCheckedOutEvent
            {
                CartId = cartId,
                UserId = "user-123",
                FirstName = "John",
                LastName = "Doe",
                Email = "john.doe@example.com",
                CouponCode = "SAVE10",
                OrderTotal = 90m,
                PaymentToken = "tok_test_0001",
                CartDetails = [new CartCheckedOutEvent.CartDetailsDto { ProductId = Guid.NewGuid(), Count = 1 }]
            }
        };

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        var savedOrder = await _dbContext.OrderHeaders.SingleAsync(x => x.Id == result.Data);
        savedOrder.CartId.ShouldBe(cartId);
    }

    [Theory]
    [InlineData("CardNumber")]
    [InlineData("CVV")]
    [InlineData("ExpiryMonthYear")]
    [InlineData("PaymentToken")]
    public void OrderHeader_When_Inspected_Then_StoresNoCardDataOrToken(string field)
    {
        // Arrange
        var properties = typeof(OrderHeader).GetProperties();

        // Act & Assert - only the last four digits are kept on an order.
        properties.ShouldNotContain(p => string.Equals(p.Name, field, StringComparison.OrdinalIgnoreCase));
        properties.ShouldContain(p => p.Name == nameof(OrderHeader.CardLast4));
    }

    [Theory]
    [InlineData("1234", true)]
    [InlineData(null, true)]
    [InlineData("123", false)]
    [InlineData("12345", false)]
    [InlineData("12a4", false)]
    [InlineData("4111111111111111", false)]
    public void Validate_When_CardLast4Given_Then_ValidOnlyForFourDigitsOrNull(string? cardLast4, bool expectedValid)
    {
        // Arrange
        var validator = new CreateOrder.Validator();
        var command = new CreateOrder.Command
        {
            CorrelationId = Guid.NewGuid(),
            Event = new CartCheckedOutEvent
            {
                UserId = "user-123",
                CouponCode = "",
                FirstName = "John",
                LastName = "Doe",
                Email = "john.doe@example.com",
                PaymentToken = "tok_test_0001",
                CardLast4 = cardLast4
            }
        };

        // Act
        var result = validator.Validate(command);

        // Assert
        result.IsValid.ShouldBe(expectedValid);
    }
}
