namespace Coupons.API.Tests.Features.Coupons;

public class GetCouponTests
{
    private readonly CouponDbContext _dbContext;

    public GetCouponTests()
    {
        var options = new DbContextOptionsBuilder<CouponDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _dbContext = new CouponDbContext(options);
    }

    [Fact]
    public async Task HandleAsync_When_CouponExists_Then_ReturnsCouponDto()
    {
        // Arrange
        var coupon = new Coupon
        {
            Id = Guid.NewGuid(),
            Code = "SAVE10",
            DiscountAmount = 10
        };
        _dbContext.Coupons.Add(coupon);
        await _dbContext.SaveChangesAsync();

        var handler = new GetCoupon.Query.Handler(_dbContext);
        var query = new GetCoupon.Query { Code = "SAVE10" };

        // Act
        var result = await handler.HandleAsync(query, CancellationToken.None);

        // Assert
        result.ShouldNotBeNull();
        result.IsError.ShouldBeFalse();
        result.Data.ShouldNotBeNull();
        result.Data.Code.ShouldBe("SAVE10");
        result.Data.DiscountAmount.ShouldBe(10);
    }

    [Fact]
    public async Task HandleAsync_When_CouponIsInactive_Then_ReturnsNullData()
    {
        // Arrange
        _dbContext.Coupons.Add(new Coupon
        {
            Id = Guid.NewGuid(),
            Code = "LEAKED50",
            DiscountAmount = 50,
            IsActive = false
        });
        await _dbContext.SaveChangesAsync();

        var handler = new GetCoupon.Query.Handler(_dbContext);
        var query = new GetCoupon.Query { Code = "LEAKED50" };

        // Act
        var result = await handler.HandleAsync(query, CancellationToken.None);

        // Assert
        result.ShouldNotBeNull();
        result.Data.ShouldBeNull();
    }

    [Fact]
    public async Task HandleAsync_When_CouponDoesNotExist_Then_ReturnsNullData()
    {
        // Arrange
        var handler = new GetCoupon.Query.Handler(_dbContext);
        var query = new GetCoupon.Query { Code = "INVALID" };

        // Act
        var result = await handler.HandleAsync(query, CancellationToken.None);

        // Assert
        result.ShouldNotBeNull();
        result.Data.ShouldBeNull();
    }


    [Fact]
    public async Task HandleAsync_When_CouponHasExpired_Then_ReturnsNullData()
    {
        // Arrange - an expired coupon reads like an unknown one, so the cart refuses to apply it.
        _dbContext.Coupons.Add(new Coupon
        {
            Id = Guid.NewGuid(),
            Code = "OLD10",
            DiscountAmount = 10,
            ExpiresAt = DateTime.UtcNow.AddMinutes(-1)
        });
        await _dbContext.SaveChangesAsync();

        var handler = new GetCoupon.Query.Handler(_dbContext);

        // Act
        var result = await handler.HandleAsync(new GetCoupon.Query { Code = "OLD10" }, CancellationToken.None);

        // Assert
        result.Data.ShouldBeNull();
    }

    [Fact]
    public async Task HandleAsync_When_CouponExpiresLater_Then_ReturnsItsExpiryAndMinimum()
    {
        // Arrange
        var expiresAt = DateTime.UtcNow.AddDays(3);
        _dbContext.Coupons.Add(new Coupon
        {
            Id = Guid.NewGuid(),
            Code = "LATER10",
            DiscountAmount = 10,
            MinOrderAmount = 40,
            ExpiresAt = expiresAt,
            MaxUses = 100,
            MaxUsesPerUser = 1
        });
        await _dbContext.SaveChangesAsync();

        var handler = new GetCoupon.Query.Handler(_dbContext);

        // Act
        var result = await handler.HandleAsync(new GetCoupon.Query { Code = "LATER10" }, CancellationToken.None);

        // Assert - shoppers see the terms that concern them, not the use counts.
        result.Data.ShouldNotBeNull();
        result.Data.ExpiresAt.ShouldBe(expiresAt);
        result.Data.MinOrderAmount.ShouldBe(40);
        result.Data.MaxUses.ShouldBeNull();
        result.Data.UsedCount.ShouldBeNull();
    }
}
