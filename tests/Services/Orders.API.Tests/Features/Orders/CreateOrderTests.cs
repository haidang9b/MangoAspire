using EventBus.Abstractions;
using Orders.API.Entities;
using System.Text.Json;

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

    [Fact]
    public async Task HandleAsync_When_LinesCarryProductNameAndPrice_Then_StoresThemOnEachOrderLine()
    {
        // Arrange - BUG-ORDER-001: the order's lines used to keep only the product id and count.
        var handler = new CreateOrder.Handler(_dbContext, _outboxMock.Object);
        var smoothieId = Guid.NewGuid();
        var pieId = Guid.NewGuid();
        var command = new CreateOrder.Command
        {
            CorrelationId = Guid.NewGuid(),
            Event = new CartCheckedOutEvent
            {
                UserId = "user-123",
                FirstName = "John",
                LastName = "Doe",
                Email = "john.doe@example.com",
                CouponCode = "",
                OrderTotal = 37.75m,
                PaymentToken = "tok_test_0001",
                CartDetails =
                [
                    new CartCheckedOutEvent.CartDetailsDto { ProductId = smoothieId, Count = 2, ProductName = "Mango Smoothie", Price = 12.50m },
                    new CartCheckedOutEvent.CartDetailsDto { ProductId = pieId, Count = 3, ProductName = "Apple Pie", Price = 4.25m }
                ]
            }
        };

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        var lines = await _dbContext.Set<OrderDetails>().Where(d => d.OrderHeaderId == result.Data).ToListAsync();
        lines.Count.ShouldBe(2);
        var smoothie = lines.Single(d => d.ProductId == smoothieId);
        smoothie.ProductName.ShouldBe("Mango Smoothie");
        smoothie.Price.ShouldBe(12.50m);
        smoothie.Count.ShouldBe(2);
        var pie = lines.Single(d => d.ProductId == pieId);
        pie.ProductName.ShouldBe("Apple Pie");
        pie.Price.ShouldBe(4.25m);
        pie.Count.ShouldBe(3);
    }

    [Fact]
    public async Task HandleAsync_When_MessagePredatesProductNameAndPrice_Then_CreatesOrderWithNullNameAndZeroPrice()
    {
        // Arrange - a CreateOrderCommand queued before BUG-ORDER-001 (no ProductName or Price on its
        // lines), read as the event bus reads it. It must still create the order: a validation
        // failure would dead-letter it and leave the saga waiting.
        var productId = Guid.NewGuid();
        var json = $$"""
            {"CorrelationId":"{{Guid.NewGuid()}}","CartId":"{{Guid.NewGuid()}}","Id":"{{Guid.NewGuid()}}",
             "Event":{"CartId":"{{Guid.NewGuid()}}","UserId":"user-123","CouponCode":"","OrderTotal":25.00,
              "FirstName":"John","LastName":"Doe","Email":"john.doe@example.com","PaymentToken":"tok_test_0001",
              "CardLast4":"1111","CartTotalItems":2,
              "CartDetails":[{"Id":"{{Guid.NewGuid()}}","CartHeaderId":"{{Guid.NewGuid()}}","Count":2,"ProductId":"{{productId}}"}]}
            }
            """;
        var message = JsonSerializer.Deserialize<CreateOrderCommand>(json, new EventBusSubscriptionInfo().JsonSerializerOptions);
        message.ShouldNotBeNull();
        var command = new CreateOrder.Command { CorrelationId = message.CorrelationId, Event = message.Event };
        var handler = new CreateOrder.Handler(_dbContext, _outboxMock.Object);

        // Act
        var validation = new CreateOrder.Validator().Validate(command);
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        validation.IsValid.ShouldBeTrue();
        result.IsError.ShouldBeFalse();
        var line = (await _dbContext.Set<OrderDetails>().Where(d => d.OrderHeaderId == result.Data).ToListAsync()).ShouldHaveSingleItem();
        line.ProductId.ShouldBe(productId);
        line.Count.ShouldBe(2);
        line.ProductName.ShouldBeNull();
        line.Price.ShouldBe(0m);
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
