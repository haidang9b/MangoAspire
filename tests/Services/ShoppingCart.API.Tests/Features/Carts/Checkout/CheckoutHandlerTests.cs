using EventBus.Events;
using Mango.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using ShoppingCart.API.Features.Carts.Checkout;
using System.Text.Json;

namespace ShoppingCart.API.Tests.Features.Carts;

public class CheckoutHandlerTests
{
    private readonly Mock<ICurrentUserContext> _currentUserContextMock;
    private readonly Mock<ICouponsApi> _couponsApiMock;
    private readonly Mock<IOutbox> _outboxMock;
    private readonly string _databaseName = Guid.NewGuid().ToString();
    private readonly ShoppingCartDbContext _dbContext;

    public CheckoutHandlerTests()
    {
        _currentUserContextMock = new Mock<ICurrentUserContext>();
        _couponsApiMock = new Mock<ICouponsApi>();
        _outboxMock = new Mock<IOutbox>();

        _dbContext = CreateContext();
    }

    [Fact]
    public async Task HandleAsync_When_ValidCheckoutAndNoCoupon_Then_PublishesEventAndClearsCart()
    {
        // Arrange
        var userId = "checkout-user";
        var cartHeaderId = Guid.NewGuid();
        _currentUserContextMock.Setup(c => c.UserId).Returns(userId);

        var productId = await SeedProductAsync(50.00m);

        var existingHeader = new CartHeader { Id = cartHeaderId, UserId = userId, CouponCode = "" };
        var existingDetail = new CartDetails { Id = Guid.NewGuid(), CartHeaderId = cartHeaderId, ProductId = productId, Count = 2 };

        _dbContext.CartHeaders.Add(existingHeader);
        _dbContext.CartDetails.Add(existingDetail);
        await _dbContext.SaveChangesAsync();

        var handler = new CheckoutHandler(
            _dbContext, _couponsApiMock.Object, _outboxMock.Object, _currentUserContextMock.Object, NullLogger<CheckoutHandler>.Instance);

        var requestDto = new CheckoutDto
        {
            CheckoutRequestDto = new CheckoutRequestDto
            {
                FirstName = "John",
                LastName = "Doe",
                Email = "john@example.com",
                Phone = "1234567890",
                CouponCode = "",
                CardNumber = "1234123412341234",
                CVV = "123",
                DiscountTotal = 0,
                ExpiryMonthYear = "12/25",
                OrderTotal = 100.00m,
                PickupDate = DateTime.Now.AddDays(1)
            }
        };

        // Act
        var result = await handler.HandleAsync(requestDto, CancellationToken.None);

        // Assert
        result.ShouldNotBeNull();
        result.IsError.ShouldBeFalse();
        result.Data.ShouldBeTrue();

        _outboxMockVerifySuccess(userId, cartHeaderId);

        var headerExists = await _dbContext.CartHeaders.AnyAsync(h => h.Id == cartHeaderId);
        headerExists.ShouldBeFalse();
    }

    private void _outboxMockVerifySuccess(string userId, Guid cartHeaderId)
    {
        _outboxMock.Verify(outbox => outbox.Enqueue(
           It.Is<CartCheckedOutEvent>(e =>
               e.UserId == userId &&
               e.CartId == cartHeaderId &&
               e.CartTotalItems == 2 &&
               e.OrderTotal == 100.00m)
       ), Times.Once);
    }

    [Fact]
    public async Task HandleAsync_When_ValidCheckoutWithCoupon_Then_PublishesEventAndClearsCart()
    {
        // Arrange
        var userId = "checkout-user";
        var cartHeaderId = Guid.NewGuid();
        _currentUserContextMock.Setup(c => c.UserId).Returns(userId);

        var productId = await SeedProductAsync(100.00m);

        var existingHeader = new CartHeader { Id = cartHeaderId, UserId = userId, CouponCode = "SAVE10" };
        var existingDetail = new CartDetails { Id = Guid.NewGuid(), CartHeaderId = cartHeaderId, ProductId = productId, Count = 1 };

        _dbContext.CartHeaders.Add(existingHeader);
        _dbContext.CartDetails.Add(existingDetail);
        await _dbContext.SaveChangesAsync();

        _couponsApiMock.Setup(api => api.GetCouponAsync("SAVE10"))
            .ReturnsAsync(ResultModel<CouponDto>.Create(new CouponDto { Code = "SAVE10", DiscountAmount = 10m }));

        var handler = new CheckoutHandler(
            _dbContext, _couponsApiMock.Object, _outboxMock.Object, _currentUserContextMock.Object, NullLogger<CheckoutHandler>.Instance);

        var requestDto = new CheckoutDto
        {
            CheckoutRequestDto = new CheckoutRequestDto
            {
                FirstName = "Jane",
                LastName = "Doe",
                Email = "jane@example.com",
                Phone = "0987654321",
                CouponCode = "SAVE10",
                CardNumber = "4321432143214321",
                CVV = "321",
                DiscountTotal = 10m,
                ExpiryMonthYear = "11/25",
                OrderTotal = 90.00m,
                PickupDate = DateTime.Now.AddDays(2)
            }
        };

        // Act
        var result = await handler.HandleAsync(requestDto, CancellationToken.None);

        // Assert
        result.ShouldNotBeNull();
        result.IsError.ShouldBeFalse();

        _outboxMock.Verify(outbox => outbox.Enqueue(It.IsAny<CartCheckedOutEvent>()), Times.Once);

        var headerExists = await _dbContext.CartHeaders.AnyAsync(h => h.Id == cartHeaderId);
        headerExists.ShouldBeFalse();
    }

    [Fact]
    public async Task HandleAsync_When_ClientInflatesTotals_Then_PublishesServerCalculatedTotals()
    {
        // Arrange - the client claims a bigger discount and a smaller total than the cart supports.
        // This used to be a hard failure only when the coupon lookup happened to return a value;
        // an unknown code skipped the check entirely and the client's numbers were published.
        var userId = "checkout-user";
        var cartHeaderId = Guid.NewGuid();
        _currentUserContextMock.Setup(c => c.UserId).Returns(userId);

        var productId = await SeedProductAsync(40.00m);

        var existingHeader = new CartHeader { Id = cartHeaderId, UserId = userId, CouponCode = "SAVE10" };
        var existingDetail = new CartDetails
        {
            Id = Guid.NewGuid(),
            CartHeaderId = cartHeaderId,
            ProductId = productId,
            Count = 3
        };

        _dbContext.CartHeaders.Add(existingHeader);
        _dbContext.CartDetails.Add(existingDetail);
        await _dbContext.SaveChangesAsync();

        _couponsApiMock.Setup(api => api.GetCouponAsync("SAVE10"))
            .ReturnsAsync(ResultModel<CouponDto>.Create(new CouponDto { Code = "SAVE10", DiscountAmount = 10m }));

        var handler = new CheckoutHandler(
            _dbContext, _couponsApiMock.Object, _outboxMock.Object, _currentUserContextMock.Object, NullLogger<CheckoutHandler>.Instance);

        var requestDto = new CheckoutDto
        {
            CheckoutRequestDto = new CheckoutRequestDto
            {
                FirstName = "Test",
                LastName = "User",
                Email = "test@user.com",
                CardNumber = "1",
                CVV = "1",
                ExpiryMonthYear = "1",
                CouponCode = "SAVE10",
                DiscountTotal = 99m,
                OrderTotal = 1m
            }
        };

        // Act
        await handler.HandleAsync(requestDto, CancellationToken.None);

        // Assert - 3 x 40.00 less the coupon's own 10.00, not the 1.00 the client asked for.
        _outboxMock.Verify(outbox => outbox.Enqueue(
            It.Is<CartCheckedOutEvent>(e => e.OrderTotal == 110.00m && e.DiscountTotal == 10m)),
            Times.Once);
    }

    [Fact]
    public async Task HandleAsync_When_CouponNoLongerExists_Then_ThrowsDataVerificationException()
    {
        // Arrange - Coupons.API answers 200 with a null payload for a code it does not know, so
        // this is what a coupon withdrawn between applying and checking out looks like.
        var userId = "checkout-user";
        var cartHeaderId = Guid.NewGuid();
        _currentUserContextMock.Setup(c => c.UserId).Returns(userId);

        var productId = await SeedProductAsync(25.00m);

        var existingHeader = new CartHeader { Id = cartHeaderId, UserId = userId, CouponCode = "GONE" };
        var existingDetail = new CartDetails
        {
            Id = Guid.NewGuid(),
            CartHeaderId = cartHeaderId,
            ProductId = productId,
            Count = 1
        };

        _dbContext.CartHeaders.Add(existingHeader);
        _dbContext.CartDetails.Add(existingDetail);
        await _dbContext.SaveChangesAsync();

        _couponsApiMock.Setup(api => api.GetCouponAsync("GONE"))
            .ReturnsAsync(ResultModel<CouponDto>.Create(null));

        var handler = new CheckoutHandler(
            _dbContext, _couponsApiMock.Object, _outboxMock.Object, _currentUserContextMock.Object, NullLogger<CheckoutHandler>.Instance);

        var requestDto = new CheckoutDto
        {
            CheckoutRequestDto = new CheckoutRequestDto
            {
                FirstName = "Test",
                LastName = "User",
                Email = "test@user.com",
                CardNumber = "1",
                CVV = "1",
                ExpiryMonthYear = "1",
                CouponCode = "GONE",
                DiscountTotal = 10m
            }
        };

        // Act & Assert
        await Should.ThrowAsync<DataVerificationException>(async () =>
            await handler.HandleAsync(requestDto, CancellationToken.None));

        _outboxMock.Verify(outbox => outbox.Enqueue(It.IsAny<CartCheckedOutEvent>()), Times.Never);
    }

    [Fact]
    public async Task HandleAsync_When_CheckoutSucceeds_Then_PublishesPaymentTokenAndLast4InsteadOfCard()
    {
        // Arrange
        var userId = "checkout-user";
        _currentUserContextMock.Setup(c => c.UserId).Returns(userId);
        await SeedCartAsync(userId, price: 10.00m, count: 1);

        var published = CaptureEnqueuedEvents();
        var handler = new CheckoutHandler(
            _dbContext, _couponsApiMock.Object, _outboxMock.Object, _currentUserContextMock.Object, NullLogger<CheckoutHandler>.Instance);

        // Act
        await handler.HandleAsync(CreateCheckout("4111 1111 1111 1234", "737"), CancellationToken.None);

        // Assert
        var checkedOut = published.ShouldHaveSingleItem();
        checkedOut.PaymentToken.ShouldNotBeNull();
        checkedOut.PaymentToken.ShouldStartWith("tok_");
        checkedOut.PaymentToken.Length.ShouldBeGreaterThan("tok_".Length);
        checkedOut.PaymentToken.ShouldNotContain("4111111111111234");
        checkedOut.CardLast4.ShouldBe("1234");
        JsonSerializer.Serialize(checkedOut).ShouldNotContain("4111111111111234");
    }

    [Fact]
    public async Task HandleAsync_When_SameCardChecksOutTwice_Then_PublishesDifferentTokens()
    {
        // Arrange - a token derived from the card (e.g. a hash) would repeat; a random one must not.
        var userId = "checkout-user";
        _currentUserContextMock.Setup(c => c.UserId).Returns(userId);

        var published = CaptureEnqueuedEvents();
        var handler = new CheckoutHandler(
            _dbContext, _couponsApiMock.Object, _outboxMock.Object, _currentUserContextMock.Object, NullLogger<CheckoutHandler>.Instance);

        // Act
        await SeedCartAsync(userId, price: 10.00m, count: 1);
        await handler.HandleAsync(CreateCheckout("4111111111111111", "123"), CancellationToken.None);
        await SeedCartAsync(userId, price: 10.00m, count: 1);
        await handler.HandleAsync(CreateCheckout("4111111111111111", "123"), CancellationToken.None);

        // Assert
        published.Count.ShouldBe(2);
        published[0].PaymentToken.ShouldNotBe(published[1].PaymentToken);
    }

    [Fact]
    public async Task HandleAsync_When_CardNumberHasFewerThanFourDigits_Then_PublishesNullCardLast4()
    {
        // Arrange
        var userId = "checkout-user";
        _currentUserContextMock.Setup(c => c.UserId).Returns(userId);
        await SeedCartAsync(userId, price: 10.00m, count: 1);

        var published = CaptureEnqueuedEvents();
        var handler = new CheckoutHandler(
            _dbContext, _couponsApiMock.Object, _outboxMock.Object, _currentUserContextMock.Object, NullLogger<CheckoutHandler>.Instance);

        // Act
        await handler.HandleAsync(CreateCheckout("12-3", "1"), CancellationToken.None);

        // Assert
        var checkedOut = published.ShouldHaveSingleItem();
        checkedOut.CardLast4.ShouldBeNull();
        checkedOut.PaymentToken.ShouldNotBeNullOrWhiteSpace();
    }

    [Theory]
    [InlineData("CardNumber")]
    [InlineData("CVV")]
    [InlineData("ExpiryMonthYear")]
    public void CartCheckedOutEvent_When_Inspected_Then_HasNoCardDataProperty(string cardField)
    {
        // Arrange
        var properties = typeof(CartCheckedOutEvent).GetProperties();

        // Act & Assert - the event is stored by the saga and queued in RabbitMQ.
        properties.ShouldNotContain(p => string.Equals(p.Name, cardField, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task HandleAsync_When_CartNotFound_Then_ThrowsDataVerificationException()
    {
        // Arrange
        _currentUserContextMock.Setup(c => c.UserId).Returns("non-existent");
        var handler = new CheckoutHandler(
            _dbContext, _couponsApiMock.Object, _outboxMock.Object, _currentUserContextMock.Object, NullLogger<CheckoutHandler>.Instance);

        var requestDto = new CheckoutDto
        {
            CheckoutRequestDto = new CheckoutRequestDto
            {
                FirstName = "Test",
                LastName = "User",
                Email = "test@user.com",
                CardNumber = "1",
                CVV = "1",
                ExpiryMonthYear = "1"
            }
        };

        // Act & Assert
        await Should.ThrowAsync<DataVerificationException>(async () =>
            await handler.HandleAsync(requestDto, CancellationToken.None));
    }

    [Fact]
    public async Task HandleAsync_When_CheckoutSucceeds_Then_OutboxRowHoldsNoCardData()
    {
        // Arrange - the real outbox: its row is what outbox_messages stores and the relay publishes.
        var userId = "checkout-user";
        _currentUserContextMock.Setup(c => c.UserId).Returns(userId);
        await SeedCartAsync(userId, price: 10.00m, count: 1);

        var handler = new CheckoutHandler(
            _dbContext, _couponsApiMock.Object, new DbContextOutbox(_dbContext), _currentUserContextMock.Object, NullLogger<CheckoutHandler>.Instance);

        // Act
        await handler.HandleAsync(CreateCheckout("4111 1111 1111 1234", "737"), CancellationToken.None);

        // Assert
        await using var check = CreateContext();
        var row = await check.Set<OutboxMessage>().SingleAsync();
        row.Content.ShouldNotBeNull();
        row.Content.ShouldNotContain("4111111111111234");
        row.Content.ShouldNotContain("4111 1111 1111 1234");
        row.Content.ShouldNotContain("12/30");
        row.Content.ShouldNotContain("CardNumber", Case.Insensitive);
        row.Content.ShouldNotContain("CVV", Case.Insensitive);
        row.Content.ShouldNotContain("ExpiryMonthYear", Case.Insensitive);

        var checkedOut = row.Deserialize().ShouldBeOfType<CartCheckedOutEvent>();
        checkedOut.PaymentToken.ShouldNotBeNull();
        checkedOut.PaymentToken.ShouldStartWith("tok_");
        checkedOut.CardLast4.ShouldBe("1234");
    }

    [Fact]
    public async Task HandleAsync_When_CheckoutSucceeds_Then_WritesEventToOutboxInTheCartRemovalSave()
    {
        // Arrange - the real outbox over the context the handler saves.
        var userId = "checkout-user";
        _currentUserContextMock.Setup(c => c.UserId).Returns(userId);
        var cartHeaderId = await SeedCartAsync(userId, price: 30.00m, count: 2);

        var handler = new CheckoutHandler(
            _dbContext, _couponsApiMock.Object, new DbContextOutbox(_dbContext), _currentUserContextMock.Object, NullLogger<CheckoutHandler>.Instance);

        // Act
        await handler.HandleAsync(OutboxCheckoutRequest(), CancellationToken.None);

        // Assert
        await using var check = CreateContext();
        (await check.CartHeaders.AnyAsync(h => h.Id == cartHeaderId)).ShouldBeFalse();

        var row = await check.Set<OutboxMessage>().SingleAsync();
        row.State.ShouldBe(OutboxMessageState.Pending);
        var checkedOut = row.Deserialize().ShouldBeOfType<CartCheckedOutEvent>();
        row.Id.ShouldBe(checkedOut.Id);
        checkedOut.CartId.ShouldBe(cartHeaderId);
        checkedOut.OrderTotal.ShouldBe(60.00m);
    }

    [Fact]
    public async Task HandleAsync_When_SaveFails_Then_KeepsCartAndWritesNoEvent()
    {
        // Arrange - the database rejects the save that clears the cart.
        var userId = "checkout-user";
        _currentUserContextMock.Setup(c => c.UserId).Returns(userId);
        var cartHeaderId = await SeedCartAsync(userId, price: 30.00m, count: 2);

        await using var failingContext = CreateContext(new FailingSaveInterceptor());
        var handler = new CheckoutHandler(
            failingContext, _couponsApiMock.Object, new DbContextOutbox(failingContext), _currentUserContextMock.Object, NullLogger<CheckoutHandler>.Instance);

        // Act
        await Should.ThrowAsync<DbUpdateException>(() => handler.HandleAsync(OutboxCheckoutRequest(), CancellationToken.None));

        // Assert - the cart is still there and the relay has nothing to publish.
        await using var check = CreateContext();
        (await check.CartHeaders.AnyAsync(h => h.Id == cartHeaderId)).ShouldBeTrue();
        (await check.Set<OutboxMessage>().CountAsync()).ShouldBe(0);
    }

    private ShoppingCartDbContext CreateContext(params IInterceptor[] interceptors)
        => new(new DbContextOptionsBuilder<ShoppingCartDbContext>()
            .UseInMemoryDatabase(databaseName: _databaseName)
            .AddInterceptors(interceptors)
            .Options);

    private async Task<Guid> SeedCartAsync(string userId, decimal price, int count)
    {
        var productId = await SeedProductAsync(price);
        var cartHeaderId = Guid.NewGuid();

        _dbContext.CartHeaders.Add(new CartHeader { Id = cartHeaderId, UserId = userId, CouponCode = "" });
        _dbContext.CartDetails.Add(new CartDetails { Id = Guid.NewGuid(), CartHeaderId = cartHeaderId, ProductId = productId, Count = count });
        await _dbContext.SaveChangesAsync();

        return cartHeaderId;
    }

    private static CheckoutDto OutboxCheckoutRequest() => new()
    {
        CheckoutRequestDto = new CheckoutRequestDto
        {
            FirstName = "Test",
            LastName = "User",
            Email = "test@user.com",
            Phone = "1234567890",
            CardNumber = "1",
            CVV = "1",
            ExpiryMonthYear = "1",
            OrderTotal = 60.00m
        }
    };

    private List<CartCheckedOutEvent> CaptureEnqueuedEvents()
    {
        var published = new List<CartCheckedOutEvent>();
        _outboxMock
            .Setup(outbox => outbox.Enqueue(It.IsAny<CartCheckedOutEvent>()))
            .Callback<IntegrationEvent>(e => published.Add((CartCheckedOutEvent)e));

        return published;
    }

    private static CheckoutDto CreateCheckout(string cardNumber, string cvv) => new()
    {
        CheckoutRequestDto = new CheckoutRequestDto
        {
            FirstName = "Test",
            LastName = "User",
            Email = "test@user.com",
            Phone = "1234567890",
            CardNumber = cardNumber,
            CVV = cvv,
            ExpiryMonthYear = "12/30",
            OrderTotal = 10.00m
        }
    };

    private sealed class FailingSaveInterceptor : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
            => throw new DbUpdateException("Database unavailable");
    }

    /// <summary>
    /// Seeds a replicated product. Totals are now computed from these prices rather than taken
    /// from the request, so a cart line without one is not a scenario that can reach the handler.
    /// </summary>
    private async Task<Guid> SeedProductAsync(decimal price)
    {
        var id = Guid.NewGuid();

        _dbContext.Products.Add(new Product
        {
            Id = id,
            Name = "Test Product",
            Price = price,
            Description = "Test Description",
            CategoryName = "Test Category",
            ImageUrl = "http://localhost/test.png"
        });
        await _dbContext.SaveChangesAsync();

        return id;
    }
}
