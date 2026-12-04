using Mango.Core.Exceptions;

namespace Coupons.API.Tests.Features.Coupons;

public class CreateCouponTests
{
    private readonly CouponDbContext _dbContext;
    private readonly CreateCoupon.Command.Handler _handler;

    public CreateCouponTests()
    {
        var options = new DbContextOptionsBuilder<CouponDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _dbContext = new CouponDbContext(options);
        _handler = new CreateCoupon.Command.Handler(_dbContext);
    }

    [Fact]
    public async Task HandleAsync_When_CodeIsNew_Then_SavesActiveCouponWithUpperCasedCode()
    {
        // Arrange
        var command = new CreateCoupon.Command { Code = "summer10", DiscountAmount = 12.5m };

        // Act
        var result = await _handler.HandleAsync(command, CancellationToken.None);

        // Assert
        result.IsError.ShouldBeFalse();
        var saved = await _dbContext.Coupons.SingleAsync();
        saved.Id.ShouldBe(result.Data);
        saved.Code.ShouldBe("SUMMER10");
        saved.DiscountAmount.ShouldBe(12.5m);
        saved.IsActive.ShouldBeTrue();
    }

    [Fact]
    public async Task HandleAsync_When_CodeExistsInAnotherCase_Then_ThrowsDataVerificationException()
    {
        // Arrange
        _dbContext.Coupons.Add(new Coupon { Id = Guid.NewGuid(), Code = "SUMMER10", DiscountAmount = 10 });
        await _dbContext.SaveChangesAsync();

        var command = new CreateCoupon.Command { Code = "summer10", DiscountAmount = 20 };

        // Act
        var exception = await Should.ThrowAsync<DataVerificationException>(
            () => _handler.HandleAsync(command, CancellationToken.None));

        // Assert
        exception.Message.ShouldContain("already exists");
        (await _dbContext.Coupons.CountAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task HandleAsync_When_ExistingCodeIsInactive_Then_ThrowsDataVerificationException()
    {
        // Arrange
        _dbContext.Coupons.Add(new Coupon { Id = Guid.NewGuid(), Code = "LEAKED50", DiscountAmount = 50, IsActive = false });
        await _dbContext.SaveChangesAsync();

        var command = new CreateCoupon.Command { Code = "LEAKED50", DiscountAmount = 5 };

        // Act / Assert
        await Should.ThrowAsync<DataVerificationException>(
            () => _handler.HandleAsync(command, CancellationToken.None));
    }

    [Theory]
    [InlineData("SUMMER10")]
    [InlineData("summer-10_b")]
    public void Validate_When_CodeAndAmountAreValid_Then_IsValid(string code)
    {
        // Arrange
        var validator = new CreateCoupon.Command.Validator();

        // Act
        var result = validator.Validate(new CreateCoupon.Command { Code = code, DiscountAmount = 10 });

        // Assert
        result.IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("SUMMER 10")]
    [InlineData("10/OFF")]
    [InlineData("10%OFF")]
    [InlineData("10OFF\n")]   // .NET's $ also matches before a final newline
    [InlineData(" 10OFF")]
    public void Validate_When_CodeIsMalformed_Then_IsInvalid(string code)
    {
        // Arrange
        var validator = new CreateCoupon.Command.Validator();

        // Act
        var result = validator.Validate(new CreateCoupon.Command { Code = code, DiscountAmount = 10 });

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(e => e.PropertyName == nameof(CreateCoupon.Command.Code));
    }

    [Fact]
    public void Validate_When_CodeIsLongerThan50_Then_IsInvalid()
    {
        // Arrange
        var validator = new CreateCoupon.Command.Validator();

        // Act
        var result = validator.Validate(new CreateCoupon.Command { Code = new string('A', 51), DiscountAmount = 10 });

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(e => e.PropertyName == nameof(CreateCoupon.Command.Code));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Validate_When_DiscountAmountIsNotPositive_Then_IsInvalid(decimal amount)
    {
        // Arrange
        var validator = new CreateCoupon.Command.Validator();

        // Act
        var result = validator.Validate(new CreateCoupon.Command { Code = "SUMMER10", DiscountAmount = amount });

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(e => e.PropertyName == nameof(CreateCoupon.Command.DiscountAmount));
    }
}
