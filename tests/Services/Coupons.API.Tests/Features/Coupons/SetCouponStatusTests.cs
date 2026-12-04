using Mango.Core.Exceptions;

namespace Coupons.API.Tests.Features.Coupons;

public class SetCouponStatusTests
{
    private readonly CouponDbContext _dbContext;
    private readonly SetCouponStatus.Command.Handler _handler;

    public SetCouponStatusTests()
    {
        var options = new DbContextOptionsBuilder<CouponDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _dbContext = new CouponDbContext(options);
        _handler = new SetCouponStatus.Command.Handler(_dbContext);
    }

    [Fact]
    public async Task HandleAsync_When_Deactivated_Then_IsInactiveAndDiscountUnchanged()
    {
        // Arrange
        var id = Guid.NewGuid();
        _dbContext.Coupons.Add(new Coupon { Id = id, Code = "LEAKED50", DiscountAmount = 50, IsActive = true });
        await _dbContext.SaveChangesAsync();

        // Act
        var result = await _handler.HandleAsync(new SetCouponStatus.Command { Id = id, IsActive = false }, CancellationToken.None);

        // Assert
        result.Data.ShouldBeTrue();
        var saved = await _dbContext.Coupons.AsNoTracking().SingleAsync();
        saved.IsActive.ShouldBeFalse();
        saved.DiscountAmount.ShouldBe(50);
    }

    [Fact]
    public async Task HandleAsync_When_Reactivated_Then_IsActive()
    {
        // Arrange
        var id = Guid.NewGuid();
        _dbContext.Coupons.Add(new Coupon { Id = id, Code = "LEAKED50", DiscountAmount = 50, IsActive = false });
        await _dbContext.SaveChangesAsync();

        // Act
        await _handler.HandleAsync(new SetCouponStatus.Command { Id = id, IsActive = true }, CancellationToken.None);

        // Assert
        var saved = await _dbContext.Coupons.AsNoTracking().SingleAsync();
        saved.IsActive.ShouldBeTrue();
    }

    [Fact]
    public async Task HandleAsync_When_CouponNotFound_Then_ThrowsDataVerificationException()
    {
        // Arrange
        var command = new SetCouponStatus.Command { Id = Guid.NewGuid(), IsActive = false };

        // Act
        var exception = await Should.ThrowAsync<DataVerificationException>(
            () => _handler.HandleAsync(command, CancellationToken.None));

        // Assert
        exception.Message.ShouldBe("Coupon not found");
    }

    [Fact]
    public void Validate_When_IdIsEmpty_Then_IsInvalid()
    {
        // Arrange
        var validator = new SetCouponStatus.Command.Validator();

        // Act
        var result = validator.Validate(new SetCouponStatus.Command { Id = Guid.Empty, IsActive = true });

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(e => e.PropertyName == nameof(SetCouponStatus.Command.Id));
    }
}
