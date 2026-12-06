namespace ShoppingCart.API.Tests.Features.Carts;

public class ApplyCouponTests
{
    private readonly Mock<ICurrentUserContext> _currentUserContextMock;
    private readonly Mock<ICouponsApi> _couponsApiMock;
    private readonly ShoppingCartDbContext _dbContext;

    public ApplyCouponTests()
    {
        _currentUserContextMock = new Mock<ICurrentUserContext>();
        _couponsApiMock = new Mock<ICouponsApi>();

        var options = new DbContextOptionsBuilder<ShoppingCartDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _dbContext = new ShoppingCartDbContext(options);
    }

    [Fact]
    public async Task HandleAsync_When_CouponValid_Then_UpdatesCartHeader()
    {
        // Arrange
        var userId = "test-user";
        _currentUserContextMock.Setup(c => c.UserId).Returns(userId);

        var header = new CartHeader { Id = Guid.NewGuid(), UserId = userId, CouponCode = "" };
        _dbContext.CartHeaders.Add(header);
        await _dbContext.SaveChangesAsync();

        _couponsApiMock.Setup(api => api.GetCouponAsync("SAVE10", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResultModel<CouponDto>.Create(new CouponDto { Code = "SAVE10", DiscountAmount = 10 }));

        var handler = new ApplyCoupon.Handler(_dbContext, _couponsApiMock.Object, _currentUserContextMock.Object);
        var command = new ApplyCoupon.Command { CouponCode = "SAVE10" };

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        result.Data.ShouldBeTrue();
        var updatedHeader = await _dbContext.CartHeaders.FirstOrDefaultAsync(h => h.UserId == userId);
        updatedHeader!.CouponCode.ShouldBe("SAVE10");
    }

    [Fact]
    public async Task HandleAsync_When_GivenTheRequestToken_Then_PassesItToTheCouponLookup()
    {
        // Arrange - REFACTOR-CONFIG-001: a customer who leaves cancels the call to Coupons.API too.
        var userId = "test-user";
        _currentUserContextMock.Setup(c => c.UserId).Returns(userId);
        _dbContext.CartHeaders.Add(new CartHeader { Id = Guid.NewGuid(), UserId = userId, CouponCode = "" });
        await _dbContext.SaveChangesAsync();
        using var request = new CancellationTokenSource();
        _couponsApiMock.Setup(api => api.GetCouponAsync("SAVE10", request.Token))
            .ReturnsAsync(ResultModel<CouponDto>.Create(new CouponDto { Code = "SAVE10", DiscountAmount = 10 }));
        var handler = new ApplyCoupon.Handler(_dbContext, _couponsApiMock.Object, _currentUserContextMock.Object);

        // Act
        await handler.HandleAsync(new ApplyCoupon.Command { CouponCode = "SAVE10" }, request.Token);

        // Assert
        _couponsApiMock.Verify(api => api.GetCouponAsync("SAVE10", request.Token), Times.Once);
    }

    [Fact]
    public async Task HandleAsync_When_CouponUnknownOrInactive_Then_ThrowsAndLeavesCartUnchanged()
    {
        // Arrange — Coupons.API answers a null payload both for an unknown code and for one an
        // admin has deactivated.
        var userId = "test-user";
        _currentUserContextMock.Setup(c => c.UserId).Returns(userId);

        _dbContext.CartHeaders.Add(new CartHeader { Id = Guid.NewGuid(), UserId = userId, CouponCode = "" });
        await _dbContext.SaveChangesAsync();

        _couponsApiMock.Setup(api => api.GetCouponAsync("LEAKED50", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResultModel<CouponDto>.Create(null));

        var handler = new ApplyCoupon.Handler(_dbContext, _couponsApiMock.Object, _currentUserContextMock.Object);
        var command = new ApplyCoupon.Command { CouponCode = "LEAKED50" };

        // Act
        var exception = await Should.ThrowAsync<DataVerificationException>(
            () => handler.HandleAsync(command, CancellationToken.None));

        // Assert
        exception.Message.ShouldContain("not valid");
        var header = await _dbContext.CartHeaders.AsNoTracking().SingleAsync(h => h.UserId == userId);
        header.CouponCode.ShouldBe("");
    }
}
