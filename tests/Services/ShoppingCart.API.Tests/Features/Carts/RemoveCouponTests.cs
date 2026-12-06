namespace ShoppingCart.API.Tests.Features.Carts;

public class RemoveCouponTests
{
    private readonly ShoppingCartDbContext _dbContext;

    public RemoveCouponTests()
    {
        var options = new DbContextOptionsBuilder<ShoppingCartDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _dbContext = new ShoppingCartDbContext(options);
    }

    [Fact]
    public async Task HandleAsync_When_HeaderExists_Then_RemovesCouponCode()
    {
        // Arrange
        var userId = "test-user";

        var header = new CartHeader { Id = Guid.NewGuid(), UserId = userId, CouponCode = "SAVE10" };
        _dbContext.CartHeaders.Add(header);
        await _dbContext.SaveChangesAsync();

        var handler = new RemoveCoupon.Handler(_dbContext);
        var command = new RemoveCoupon.Command { UserId = userId };

        // Act
        var result = await handler.HandleAsync(command, CancellationToken.None);

        // Assert
        result.Data.ShouldBeTrue();
        var updatedHeader = await _dbContext.CartHeaders.FirstOrDefaultAsync(h => h.UserId == userId);
        updatedHeader!.CouponCode.ShouldBe("");
    }

    [Fact]
    public async Task HandleAsync_When_UserHasNoCart_Then_ThrowsDataVerificationExceptionAndLeavesOtherCarts()
    {
        // Arrange - another customer's cart must not be touched.
        _dbContext.CartHeaders.Add(new CartHeader { Id = Guid.NewGuid(), UserId = "other-user", CouponCode = "SAVE10" });
        await _dbContext.SaveChangesAsync();

        var handler = new RemoveCoupon.Handler(_dbContext);
        var command = new RemoveCoupon.Command { UserId = "test-user" };

        // Act / Assert
        await Should.ThrowAsync<DataVerificationException>(() => handler.HandleAsync(command, CancellationToken.None));
        (await _dbContext.CartHeaders.SingleAsync(h => h.UserId == "other-user")).CouponCode.ShouldBe("SAVE10");
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void Validate_When_UserIdIsMissing_Then_IsInvalid(string? userId)
    {
        // Arrange - the route sends an empty id when the token carries no user id.
        var validator = new RemoveCoupon.Validator();

        // Act
        var result = validator.Validate(new RemoveCoupon.Command { UserId = userId! });

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(e => e.PropertyName == nameof(RemoveCoupon.Command.UserId));
    }

    [Fact]
    public void Validate_When_UserIdIsSet_Then_IsValid()
    {
        // Arrange
        var validator = new RemoveCoupon.Validator();

        // Act
        var result = validator.Validate(new RemoveCoupon.Command { UserId = "test-user" });

        // Assert
        result.IsValid.ShouldBeTrue();
    }
}
