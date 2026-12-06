using Mango.Core.Exceptions;

namespace Coupons.API.Tests.Features.Coupons;

public class UpdateCouponTests
{
    private readonly CouponDbContext _dbContext;
    private readonly UpdateCoupon.Command.Handler _handler;

    public UpdateCouponTests()
    {
        var options = new DbContextOptionsBuilder<CouponDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _dbContext = new CouponDbContext(options);
        _handler = new UpdateCoupon.Command.Handler(_dbContext);
    }

    [Fact]
    public async Task HandleAsync_When_CouponExists_Then_UpdatesDiscountButNotCodeOrStatus()
    {
        // Arrange
        var id = Guid.NewGuid();
        _dbContext.Coupons.Add(new Coupon { Id = id, Code = "SUMMER10", DiscountAmount = 10, IsActive = true });
        await _dbContext.SaveChangesAsync();

        var command = new UpdateCoupon.Command { Id = id, DiscountAmount = 15 };

        // Act
        var result = await _handler.HandleAsync(command, CancellationToken.None);

        // Assert
        result.Data.ShouldBeTrue();
        var saved = await _dbContext.Coupons.AsNoTracking().SingleAsync();
        saved.Code.ShouldBe("SUMMER10");
        saved.DiscountAmount.ShouldBe(15);
        saved.IsActive.ShouldBeTrue();
    }

    [Fact]
    public async Task HandleAsync_When_CouponIsInactive_Then_StaysInactive()
    {
        // Arrange: another admin deactivated it after this admin's page loaded. Editing the
        // discount from that stale page must not switch it back on.
        var id = Guid.NewGuid();
        _dbContext.Coupons.Add(new Coupon { Id = id, Code = "LEAKED50", DiscountAmount = 50, IsActive = false });
        await _dbContext.SaveChangesAsync();

        var command = new UpdateCoupon.Command { Id = id, DiscountAmount = 40 };

        // Act
        await _handler.HandleAsync(command, CancellationToken.None);

        // Assert
        var saved = await _dbContext.Coupons.AsNoTracking().SingleAsync();
        saved.IsActive.ShouldBeFalse();
        saved.DiscountAmount.ShouldBe(40);
    }

    [Fact]
    public async Task HandleAsync_When_CouponNotFound_Then_ThrowsDataVerificationException()
    {
        // Arrange
        var command = new UpdateCoupon.Command { Id = Guid.NewGuid(), DiscountAmount = 10 };

        // Act
        var exception = await Should.ThrowAsync<DataVerificationException>(
            () => _handler.HandleAsync(command, CancellationToken.None));

        // Assert
        exception.Message.ShouldBe("Coupon not found");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Validate_When_DiscountAmountIsNotPositive_Then_IsInvalid(decimal amount)
    {
        // Arrange
        var validator = new UpdateCoupon.Command.Validator();

        // Act
        var result = validator.Validate(new UpdateCoupon.Command { Id = Guid.NewGuid(), DiscountAmount = amount });

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(e => e.PropertyName == nameof(UpdateCoupon.Command.DiscountAmount));
    }

    [Fact]
    public void Validate_When_DiscountHasMoreThanTwoDecimals_Then_IsInvalid()
    {
        // Arrange
        var validator = new UpdateCoupon.Command.Validator();

        // Act
        var result = validator.Validate(new UpdateCoupon.Command { Id = Guid.NewGuid(), DiscountAmount = 2.555m });

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(e => e.PropertyName == nameof(UpdateCoupon.Command.DiscountAmount));
    }

    [Fact]
    public void Validate_When_IdIsEmpty_Then_IsInvalid()
    {
        // Arrange
        var validator = new UpdateCoupon.Command.Validator();

        // Act
        var result = validator.Validate(new UpdateCoupon.Command { Id = Guid.Empty, DiscountAmount = 10 });

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(e => e.PropertyName == nameof(UpdateCoupon.Command.Id));
    }

    [Fact]
    public void Validate_When_CommandIsValid_Then_IsValid()
    {
        // Arrange
        var validator = new UpdateCoupon.Command.Validator();

        // Act
        var result = validator.Validate(new UpdateCoupon.Command { Id = Guid.NewGuid(), DiscountAmount = 0.01m });

        // Assert
        result.IsValid.ShouldBeTrue();
    }


    [Fact]
    public async Task HandleAsync_When_LimitsGiven_Then_ReplacesTheTermsTogether()
    {
        // Arrange
        var id = Guid.NewGuid();
        _dbContext.Coupons.Add(new Coupon { Id = id, Code = "SUMMER10", DiscountAmount = 10, MaxUses = 3, IsActive = true });
        await _dbContext.SaveChangesAsync();
        var expiresAt = DateTimeOffset.UtcNow.AddDays(10);

        var command = new UpdateCoupon.Command
        {
            Id = id,
            DiscountAmount = 12,
            MinOrderAmount = 30,
            ExpiresAt = expiresAt,
            MaxUsesPerUser = 1
        };

        // Act
        await _handler.HandleAsync(command, CancellationToken.None);

        // Assert - an omitted limit (MaxUses) is cleared: the form always sends every term.
        var saved = await _dbContext.Coupons.AsNoTracking().SingleAsync();
        saved.DiscountAmount.ShouldBe(12);
        saved.MinOrderAmount.ShouldBe(30);
        saved.ExpiresAt.ShouldBe(expiresAt.UtcDateTime);
        saved.MaxUses.ShouldBeNull();
        saved.MaxUsesPerUser.ShouldBe(1);
        saved.IsActive.ShouldBeTrue();
    }

    [Theory]
    [InlineData(10, null, null)]   // minimum not above the discount
    [InlineData(null, 0, null)]
    [InlineData(null, null, 0)]
    [InlineData(null, 2, 3)]       // more per customer than in total
    public void Validate_When_LimitsInvalid_Then_IsInvalid(int? minOrderAmount, int? maxUses, int? maxUsesPerUser)
    {
        // Arrange
        var validator = new UpdateCoupon.Command.Validator();

        // Act
        var result = validator.Validate(new UpdateCoupon.Command
        {
            Id = Guid.NewGuid(),
            DiscountAmount = 10,
            MinOrderAmount = minOrderAmount,
            MaxUses = maxUses,
            MaxUsesPerUser = maxUsesPerUser
        });

        // Assert
        result.IsValid.ShouldBeFalse();
    }
}
