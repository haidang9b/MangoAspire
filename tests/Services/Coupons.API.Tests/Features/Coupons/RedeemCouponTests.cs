using Mango.Core.Exceptions;

namespace Coupons.API.Tests.Features.Coupons;

/// <summary>
/// The rules checkout relies on. The row lock that serialises racing redemptions needs a relational
/// provider, so it is skipped on EF InMemory; everything else runs as in production.
/// </summary>
public class RedeemCouponTests
{
    private const string Shopper = "shopper-1";
    private const string OtherShopper = "shopper-2";

    private readonly CouponDbContext _dbContext;
    private readonly RedeemCoupon.Command.Handler _handler;

    public RedeemCouponTests()
    {
        var options = new DbContextOptionsBuilder<CouponDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _dbContext = new CouponDbContext(options);
        _handler = new RedeemCoupon.Command.Handler(_dbContext);
    }

    [Fact]
    public async Task HandleAsync_When_CouponValid_Then_CountsOneUseAndReturnsDiscount()
    {
        // Arrange
        var coupon = await SeedCouponAsync();
        var cartId = Guid.NewGuid();

        // Act
        var result = await _handler.HandleAsync(Redeem(cartId: cartId), CancellationToken.None);

        // Assert
        result.IsError.ShouldBeFalse();
        result.Data!.Code.ShouldBe("SAVE10");
        result.Data.DiscountAmount.ShouldBe(10m);
        var use = await _dbContext.CouponRedemptions.AsNoTracking().SingleAsync();
        use.CouponId.ShouldBe(coupon.Id);
        use.UserId.ShouldBe(Shopper);
        use.CartId.ShouldBe(cartId);
        use.ReleasedAt.ShouldBeNull();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HandleAsync_When_CouponUnknownOrInactive_Then_RefusesAsNoLongerAvailable(bool exists)
    {
        // Arrange
        if (exists)
        {
            await SeedCouponAsync(c => c.IsActive = false);
        }

        // Act
        var exception = await Should.ThrowAsync<DataVerificationException>(
            () => _handler.HandleAsync(Redeem(), CancellationToken.None));

        // Assert
        exception.Message.ShouldContain("no longer available");
        (await _dbContext.CouponRedemptions.CountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task HandleAsync_When_CouponExpired_Then_RefusesAndCountsNothing()
    {
        // Arrange
        await SeedCouponAsync(c => c.ExpiresAt = DateTime.UtcNow.AddMinutes(-1));

        // Act
        var exception = await Should.ThrowAsync<DataVerificationException>(
            () => _handler.HandleAsync(Redeem(), CancellationToken.None));

        // Assert
        exception.Message.ShouldContain("has expired");
        (await _dbContext.CouponRedemptions.CountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task HandleAsync_When_CouponExpiresLater_Then_CountsUse()
    {
        // Arrange
        await SeedCouponAsync(c => c.ExpiresAt = DateTime.UtcNow.AddDays(1));

        // Act
        var result = await _handler.HandleAsync(Redeem(), CancellationToken.None);

        // Assert
        result.IsError.ShouldBeFalse();
        (await _dbContext.CouponRedemptions.CountAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task HandleAsync_When_SubtotalBelowMinimumOrder_Then_RefusesNamingTheMinimum()
    {
        // Arrange
        await SeedCouponAsync(c => c.MinOrderAmount = 50m);

        // Act
        var exception = await Should.ThrowAsync<DataVerificationException>(
            () => _handler.HandleAsync(Redeem(subtotal: 49.99m), CancellationToken.None));

        // Assert
        exception.Message.ShouldBe("That coupon needs an order of at least 50.00.");
        (await _dbContext.CouponRedemptions.CountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task HandleAsync_When_SubtotalAtMinimumOrder_Then_CountsUse()
    {
        // Arrange
        await SeedCouponAsync(c => c.MinOrderAmount = 50m);

        // Act
        var result = await _handler.HandleAsync(Redeem(subtotal: 50m), CancellationToken.None);

        // Assert
        result.IsError.ShouldBeFalse();
        (await _dbContext.CouponRedemptions.CountAsync()).ShouldBe(1);
    }

    [Theory]
    [InlineData("10")]
    [InlineData("9.99")]
    [InlineData("0.01")]
    public async Task HandleAsync_When_DiscountCoversSubtotal_Then_RefusesAndCountsNothing(string subtotal)
    {
        // Arrange - a "100%" coupon: a zero total cannot be paid, and used to strand the stock.
        await SeedCouponAsync(c => c.DiscountAmount = 10m);

        // Act
        var exception = await Should.ThrowAsync<DataVerificationException>(
            () => _handler.HandleAsync(Redeem(subtotal: decimal.Parse(subtotal, System.Globalization.CultureInfo.InvariantCulture)), CancellationToken.None));

        // Assert
        exception.Message.ShouldBe(RedeemCoupon.CoversWholeOrderMessage);
        (await _dbContext.CouponRedemptions.CountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task HandleAsync_When_MaxUsesReached_Then_RefusesAsFullyRedeemed()
    {
        // Arrange
        var coupon = await SeedCouponAsync(c => c.MaxUses = 2);
        await SeedUseAsync(coupon.Id, Shopper);
        await SeedUseAsync(coupon.Id, OtherShopper);

        // Act
        var exception = await Should.ThrowAsync<DataVerificationException>(
            () => _handler.HandleAsync(Redeem(userId: "shopper-3"), CancellationToken.None));

        // Assert
        exception.Message.ShouldBe(RedeemCoupon.FullyRedeemedMessage);
        (await _dbContext.CouponRedemptions.CountAsync()).ShouldBe(2);
    }

    [Fact]
    public async Task HandleAsync_When_OnlyGivenBackUsesFillMaxUses_Then_CountsUse()
    {
        // Arrange - a failed checkout's use was given back, so it no longer counts.
        var coupon = await SeedCouponAsync(c => c.MaxUses = 1);
        await SeedUseAsync(coupon.Id, OtherShopper, released: true);

        // Act
        var result = await _handler.HandleAsync(Redeem(), CancellationToken.None);

        // Assert
        result.IsError.ShouldBeFalse();
        (await _dbContext.CouponRedemptions.CountAsync(r => r.ReleasedAt == null)).ShouldBe(1);
    }

    [Fact]
    public async Task HandleAsync_When_ShopperReachedMaxUsesPerUser_Then_RefusesThemButNotAnotherShopper()
    {
        // Arrange
        var coupon = await SeedCouponAsync(c => c.MaxUsesPerUser = 1);
        await SeedUseAsync(coupon.Id, Shopper);

        // Act
        var exception = await Should.ThrowAsync<DataVerificationException>(
            () => _handler.HandleAsync(Redeem(userId: Shopper), CancellationToken.None));
        var other = await _handler.HandleAsync(Redeem(userId: OtherShopper), CancellationToken.None);

        // Assert
        exception.Message.ShouldBe(RedeemCoupon.AlreadyUsedMessage);
        exception.Message.ShouldContain("already used");
        other.IsError.ShouldBeFalse();
        (await _dbContext.CouponRedemptions.CountAsync(r => r.UserId == Shopper)).ShouldBe(1);
        (await _dbContext.CouponRedemptions.CountAsync(r => r.UserId == OtherShopper)).ShouldBe(1);
    }

    [Fact]
    public async Task HandleAsync_When_NoLimitsSet_Then_CountsEveryUse()
    {
        // Arrange - existing coupons have no limits after the migration, and behave as before.
        await SeedCouponAsync();

        // Act
        for (var i = 0; i < 3; i++)
        {
            await _handler.HandleAsync(Redeem(userId: Shopper, cartId: Guid.NewGuid()), CancellationToken.None);
        }

        // Assert
        (await _dbContext.CouponRedemptions.CountAsync(r => r.UserId == Shopper && r.ReleasedAt == null)).ShouldBe(3);
    }

    [Fact]
    public async Task HandleAsync_When_SameCartRedeemedTwice_Then_CountsOneUse()
    {
        // Arrange - an HTTP retry or a double submit; this use fills the only one there is, so the
        // repeat must find it before checking the limit.
        await SeedCouponAsync(c => { c.MaxUses = 1; c.MaxUsesPerUser = 1; });
        var cartId = Guid.NewGuid();
        await _handler.HandleAsync(Redeem(cartId: cartId), CancellationToken.None);

        // Act
        var repeat = await _handler.HandleAsync(Redeem(cartId: cartId), CancellationToken.None);

        // Assert
        repeat.IsError.ShouldBeFalse();
        repeat.Data!.DiscountAmount.ShouldBe(10m);
        (await _dbContext.CouponRedemptions.CountAsync()).ShouldBe(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HandleAsync_When_CountedCartRetriedAfterDeactivationOrExpiry_Then_HonoursTheCountedUse(bool deactivated)
    {
        // Arrange - the use was counted, ShoppingCart's save failed, and the coupon was switched off
        // or expired before the retry. Refusing now would leave the use counted with nothing to give
        // it back.
        var coupon = await SeedCouponAsync();
        var cartId = Guid.NewGuid();
        await SeedUseAsync(coupon.Id, Shopper, cartId: cartId);
        if (deactivated)
        {
            coupon.IsActive = false;
        }
        else
        {
            coupon.ExpiresAt = DateTime.UtcNow.AddMinutes(-1);
        }
        await _dbContext.SaveChangesAsync();

        // Act
        var result = await _handler.HandleAsync(Redeem(cartId: cartId), CancellationToken.None);

        // Assert
        result.IsError.ShouldBeFalse();
        result.Data!.DiscountAmount.ShouldBe(10m);
        (await _dbContext.CouponRedemptions.CountAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task HandleAsync_When_CountedCartNowBelowMinimum_Then_StillRefuses()
    {
        // Arrange - the subtotal rules depend on the cart as it is now, so they apply on a retry too.
        var coupon = await SeedCouponAsync(c => c.MinOrderAmount = 50m);
        var cartId = Guid.NewGuid();
        await SeedUseAsync(coupon.Id, Shopper, cartId: cartId);

        // Act
        var exception = await Should.ThrowAsync<DataVerificationException>(
            () => _handler.HandleAsync(Redeem(cartId: cartId, subtotal: 40m), CancellationToken.None));

        // Assert
        exception.Message.ShouldContain("at least 50.00");
    }

    [Fact]
    public async Task HandleAsync_When_CartUseWasGivenBack_Then_CountsItAgain()
    {
        // Arrange - the cart's first checkout failed and its use was given back.
        var coupon = await SeedCouponAsync(c => c.MaxUsesPerUser = 1);
        var cartId = Guid.NewGuid();
        var releasedAt = DateTime.UtcNow.AddMinutes(-5);
        _dbContext.CouponRedemptions.Add(new CouponRedemption
        {
            Id = Guid.NewGuid(),
            CouponId = coupon.Id,
            UserId = Shopper,
            CartId = cartId,
            RedeemedAt = DateTime.UtcNow.AddMinutes(-10),
            ReleasedAt = releasedAt
        });
        await _dbContext.SaveChangesAsync();

        // Act
        var result = await _handler.HandleAsync(Redeem(cartId: cartId), CancellationToken.None);

        // Assert
        result.IsError.ShouldBeFalse();
        var use = await _dbContext.CouponRedemptions.AsNoTracking().SingleAsync();
        use.ReleasedAt.ShouldBeNull();
        use.RedeemedAt.ShouldBeGreaterThan(releasedAt);
    }

    [Fact]
    public async Task HandleAsync_When_GivenBackCartUseButLimitReachedSince_Then_Refuses()
    {
        // Arrange - while the use was given back, another checkout took the last one.
        var coupon = await SeedCouponAsync(c => c.MaxUses = 1);
        var cartId = Guid.NewGuid();
        await SeedUseAsync(coupon.Id, Shopper, released: true, cartId: cartId);
        await SeedUseAsync(coupon.Id, OtherShopper);

        // Act
        var exception = await Should.ThrowAsync<DataVerificationException>(
            () => _handler.HandleAsync(Redeem(cartId: cartId), CancellationToken.None));

        // Assert
        exception.Message.ShouldBe(RedeemCoupon.FullyRedeemedMessage);
    }

    [Fact]
    public async Task HandleAsync_When_CartIdBelongsToAnotherShoppersUse_Then_Refuses()
    {
        // Arrange
        var coupon = await SeedCouponAsync();
        var cartId = Guid.NewGuid();
        await SeedUseAsync(coupon.Id, OtherShopper, cartId: cartId);

        // Act
        var exception = await Should.ThrowAsync<DataVerificationException>(
            () => _handler.HandleAsync(Redeem(userId: Shopper, cartId: cartId), CancellationToken.None));

        // Assert
        exception.Message.ShouldBe(RedeemCoupon.OtherShoppersCartMessage);
        (await _dbContext.CouponRedemptions.CountAsync()).ShouldBe(1);
    }

    [Theory]
    [InlineData("", "cart", 10, "shopper")]
    [InlineData("SAVE10", "", 10, "shopper")]
    [InlineData("SAVE10", "cart", 0, "shopper")]
    [InlineData("SAVE10", "cart", 10, "")]
    public void Validate_When_FieldMissing_Then_IsInvalid(string code, string cart, decimal subtotal, string userId)
    {
        // Arrange
        var validator = new RedeemCoupon.Command.Validator();
        var command = new RedeemCoupon.Command
        {
            Code = code,
            CartId = cart.Length == 0 ? Guid.Empty : Guid.NewGuid(),
            Subtotal = subtotal,
            UserId = userId
        };

        // Act
        var result = validator.Validate(command);

        // Assert
        result.IsValid.ShouldBeFalse();
    }

    private async Task<Coupon> SeedCouponAsync(Action<Coupon>? configure = null)
    {
        var coupon = new Coupon { Id = Guid.NewGuid(), Code = "SAVE10", DiscountAmount = 10m, IsActive = true };
        configure?.Invoke(coupon);
        _dbContext.Coupons.Add(coupon);
        await _dbContext.SaveChangesAsync();
        return coupon;
    }

    private async Task SeedUseAsync(Guid couponId, string userId, bool released = false, Guid? cartId = null)
    {
        _dbContext.CouponRedemptions.Add(new CouponRedemption
        {
            Id = Guid.NewGuid(),
            CouponId = couponId,
            UserId = userId,
            CartId = cartId ?? Guid.NewGuid(),
            RedeemedAt = DateTime.UtcNow.AddMinutes(-10),
            ReleasedAt = released ? DateTime.UtcNow.AddMinutes(-5) : null
        });
        await _dbContext.SaveChangesAsync();
    }

    private static RedeemCoupon.Command Redeem(string userId = Shopper, Guid? cartId = null, decimal subtotal = 50m)
        => new()
        {
            Code = "SAVE10",
            CartId = cartId ?? Guid.NewGuid(),
            Subtotal = subtotal,
            UserId = userId
        };
}
