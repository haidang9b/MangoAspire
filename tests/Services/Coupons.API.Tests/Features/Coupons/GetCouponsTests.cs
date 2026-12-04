namespace Coupons.API.Tests.Features.Coupons;

public class GetCouponsTests
{
    private readonly CouponDbContext _dbContext;

    public GetCouponsTests()
    {
        var options = new DbContextOptionsBuilder<CouponDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _dbContext = new CouponDbContext(options);
    }

    [Fact]
    public async Task HandleAsync_When_ActiveAndInactiveCouponsExist_Then_ReturnsAllOrderedByCode()
    {
        // Arrange
        _dbContext.Coupons.AddRange(
            new Coupon { Id = Guid.NewGuid(), Code = "SUMMER10", DiscountAmount = 10, IsActive = true },
            new Coupon { Id = Guid.NewGuid(), Code = "LEAKED50", DiscountAmount = 50, IsActive = false },
            new Coupon { Id = Guid.NewGuid(), Code = "AUTUMN5", DiscountAmount = 5, IsActive = true });
        await _dbContext.SaveChangesAsync();

        var handler = new GetCoupons.Query.Handler(_dbContext);

        // Act
        var result = await handler.HandleAsync(new GetCoupons.Query(), CancellationToken.None);

        // Assert
        result.IsError.ShouldBeFalse();
        result.Data.ShouldNotBeNull();
        result.Data.Select(c => c.Code).ShouldBe(["AUTUMN5", "LEAKED50", "SUMMER10"]);

        var leaked = result.Data.Single(c => c.Code == "LEAKED50");
        leaked.IsActive.ShouldBeFalse();
        leaked.DiscountAmount.ShouldBe(50);
    }

    [Fact]
    public async Task HandleAsync_When_NoCoupons_Then_ReturnsEmptyList()
    {
        // Arrange
        var handler = new GetCoupons.Query.Handler(_dbContext);

        // Act
        var result = await handler.HandleAsync(new GetCoupons.Query(), CancellationToken.None);

        // Assert
        result.Data.ShouldNotBeNull();
        result.Data.ShouldBeEmpty();
    }
}
