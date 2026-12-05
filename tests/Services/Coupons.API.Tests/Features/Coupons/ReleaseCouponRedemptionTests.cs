using Microsoft.Extensions.Logging.Abstractions;

namespace Coupons.API.Tests.Features.Coupons;

public class ReleaseCouponRedemptionTests
{
    private readonly CouponDbContext _dbContext;
    private readonly ReleaseCouponRedemption.Command.Handler _handler;

    public ReleaseCouponRedemptionTests()
    {
        var options = new DbContextOptionsBuilder<CouponDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _dbContext = new CouponDbContext(options);
        _handler = new ReleaseCouponRedemption.Command.Handler(
            _dbContext, NullLogger<ReleaseCouponRedemption.Command.Handler>.Instance);
    }

    [Fact]
    public async Task HandleAsync_When_CartHasCountedUse_Then_GivesItBack()
    {
        // Arrange
        var couponId = await SeedCouponAsync("SAVE10");
        var cartId = Guid.NewGuid();
        await SeedUseAsync(couponId, cartId);

        // Act
        var result = await _handler.HandleAsync(Release("SAVE10", cartId), CancellationToken.None);

        // Assert
        result.Data.ShouldBeTrue();
        var use = await _dbContext.CouponRedemptions.AsNoTracking().SingleAsync();
        use.ReleasedAt.ShouldNotBeNull();
    }

    [Fact]
    public async Task HandleAsync_When_NoCountedUseForCart_Then_ChangesNothing()
    {
        // Arrange - for example a checkout from before use tracking.
        var couponId = await SeedCouponAsync("SAVE10");
        await SeedUseAsync(couponId, Guid.NewGuid());

        // Act
        var result = await _handler.HandleAsync(Release("SAVE10", Guid.NewGuid()), CancellationToken.None);

        // Assert
        result.Data.ShouldBeFalse();
        (await _dbContext.CouponRedemptions.CountAsync(r => r.ReleasedAt == null)).ShouldBe(1);
    }

    [Fact]
    public async Task HandleAsync_When_SameCancellationHandledAgain_Then_ChangesNothing()
    {
        // Arrange - IdentifiedBehavior skips a redelivered event; the handler is harmless anyway.
        var couponId = await SeedCouponAsync("SAVE10");
        var cartId = Guid.NewGuid();
        await SeedUseAsync(couponId, cartId);
        var command = Release("SAVE10", cartId);
        await _handler.HandleAsync(command, CancellationToken.None);
        var releasedAt = (await _dbContext.CouponRedemptions.AsNoTracking().SingleAsync()).ReleasedAt;

        // Act
        var again = await _handler.HandleAsync(command, CancellationToken.None);

        // Assert
        again.Data.ShouldBeFalse();
        (await _dbContext.CouponRedemptions.AsNoTracking().SingleAsync()).ReleasedAt.ShouldBe(releasedAt);
    }

    [Fact]
    public async Task HandleAsync_When_CartUsedAnotherCouponToo_Then_GivesBackOnlyTheNamedCoupon()
    {
        // Arrange - the cart's earlier checkout counted another coupon, then the shopper switched.
        var namedId = await SeedCouponAsync("SAVE10");
        var otherId = await SeedCouponAsync("OTHER5");
        var cartId = Guid.NewGuid();
        await SeedUseAsync(namedId, cartId);
        await SeedUseAsync(otherId, cartId);

        // Act
        await _handler.HandleAsync(Release("SAVE10", cartId), CancellationToken.None);

        // Assert
        (await _dbContext.CouponRedemptions.SingleAsync(r => r.CouponId == namedId)).ReleasedAt.ShouldNotBeNull();
        (await _dbContext.CouponRedemptions.SingleAsync(r => r.CouponId == otherId)).ReleasedAt.ShouldBeNull();
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("SAVE10", false)]
    public void Validate_When_CodeOrCartMissing_Then_IsInvalid(string couponCode, bool hasCart)
    {
        // Arrange
        var validator = new ReleaseCouponRedemption.Command.Validator();
        var command = new ReleaseCouponRedemption.Command
        {
            Id = Guid.NewGuid(),
            CouponCode = couponCode,
            CartId = hasCart ? Guid.NewGuid() : Guid.Empty
        };

        // Act
        var result = validator.Validate(command);

        // Assert
        result.IsValid.ShouldBeFalse();
    }

    [Fact]
    public void Command_When_Inspected_Then_IsAnIdentifiedCommand()
    {
        // Arrange - IdentifiedBehavior de-duplicates only identified commands, by the event's id.
        var command = new ReleaseCouponRedemption.Command { Id = Guid.NewGuid(), CouponCode = "SAVE10", CartId = Guid.NewGuid() };

        // Act & Assert
        command.ShouldBeAssignableTo<Mango.Core.Domain.IIdentifiedCommand>();
    }

    private async Task<Guid> SeedCouponAsync(string code)
    {
        var id = Guid.NewGuid();
        _dbContext.Coupons.Add(new Coupon { Id = id, Code = code, DiscountAmount = 5m, IsActive = true });
        await _dbContext.SaveChangesAsync();
        return id;
    }

    private async Task SeedUseAsync(Guid couponId, Guid cartId)
    {
        _dbContext.CouponRedemptions.Add(new CouponRedemption
        {
            Id = Guid.NewGuid(),
            CouponId = couponId,
            UserId = "shopper-1",
            CartId = cartId,
            RedeemedAt = DateTime.UtcNow.AddMinutes(-1)
        });
        await _dbContext.SaveChangesAsync();
    }

    private static ReleaseCouponRedemption.Command Release(string code, Guid cartId)
        => new() { Id = Guid.NewGuid(), CouponCode = code, CartId = cartId };
}
