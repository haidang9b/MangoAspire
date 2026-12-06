using System.Globalization;
using Mango.Core.Exceptions;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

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
    public async Task HandleAsync_When_UniqueIndexRejectsAConcurrentDuplicate_Then_ThrowsDataVerificationException()
    {
        // Arrange: another admin inserted the same code between this handler's check and its
        // insert, so the database's unique index refuses the save.
        var options = new DbContextOptionsBuilder<CouponDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .AddInterceptors(new UniqueViolationOnSave())
            .Options;
        var handler = new CreateCoupon.Command.Handler(new CouponDbContext(options));

        // Act
        var exception = await Should.ThrowAsync<DataVerificationException>(
            () => handler.HandleAsync(new CreateCoupon.Command { Code = "RACE10", DiscountAmount = 10 }, CancellationToken.None));

        // Assert
        exception.Message.ShouldContain("already exists");
    }

    private sealed class UniqueViolationOnSave : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
            => throw new DbUpdateException(
                "An error occurred while saving the entity changes.",
                new PostgresException("duplicate key value violates unique constraint \"ix_coupons_code\"",
                    "ERROR", "ERROR", PostgresErrorCodes.UniqueViolation));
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
    [InlineData("2.555")]   // a fraction of a cent would reach the order total at checkout
    [InlineData("0.001")]
    public void Validate_When_DiscountHasMoreThanTwoDecimals_Then_IsInvalid(string amount)
    {
        // Arrange
        var validator = new CreateCoupon.Command.Validator();

        // Act
        var result = validator.Validate(new CreateCoupon.Command { Code = "SUMMER10", DiscountAmount = decimal.Parse(amount, CultureInfo.InvariantCulture) });

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(e => e.PropertyName == nameof(CreateCoupon.Command.DiscountAmount));
    }

    [Theory]
    [InlineData("2.5")]
    [InlineData("2.50")]
    [InlineData("12.99")]
    public void Validate_When_DiscountHasAtMostTwoDecimals_Then_IsValid(string amount)
    {
        // Arrange
        var validator = new CreateCoupon.Command.Validator();

        // Act
        var result = validator.Validate(new CreateCoupon.Command { Code = "SUMMER10", DiscountAmount = decimal.Parse(amount, CultureInfo.InvariantCulture) });

        // Assert
        result.IsValid.ShouldBeTrue();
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


    [Fact]
    public async Task HandleAsync_When_LimitsGiven_Then_SavesThemWithExpiryInUtc()
    {
        // Arrange
        var expiresAt = new DateTimeOffset(2027, 1, 31, 23, 59, 0, TimeSpan.FromHours(7));
        var command = new CreateCoupon.Command
        {
            Code = "NEWYEAR",
            DiscountAmount = 10,
            MinOrderAmount = 50,
            ExpiresAt = expiresAt,
            MaxUses = 100,
            MaxUsesPerUser = 1
        };

        // Act
        await _handler.HandleAsync(command, CancellationToken.None);

        // Assert
        var saved = await _dbContext.Coupons.SingleAsync();
        saved.MinOrderAmount.ShouldBe(50);
        saved.ExpiresAt.ShouldBe(expiresAt.UtcDateTime);
        saved.ExpiresAt!.Value.Kind.ShouldBe(DateTimeKind.Utc);
        saved.MaxUses.ShouldBe(100);
        saved.MaxUsesPerUser.ShouldBe(1);
    }

    [Fact]
    public async Task HandleAsync_When_LimitsOmitted_Then_SavesCouponWithoutLimits()
    {
        // Arrange
        var command = new CreateCoupon.Command { Code = "PLAIN", DiscountAmount = 10 };

        // Act
        await _handler.HandleAsync(command, CancellationToken.None);

        // Assert
        var saved = await _dbContext.Coupons.SingleAsync();
        saved.MinOrderAmount.ShouldBeNull();
        saved.ExpiresAt.ShouldBeNull();
        saved.MaxUses.ShouldBeNull();
        saved.MaxUsesPerUser.ShouldBeNull();
    }

    [Theory]
    [InlineData("10")]      // at the discount: every order at the minimum would be refused
    [InlineData("9.99")]
    [InlineData("50.001")]  // a fraction of a cent
    public void Validate_When_MinOrderAmountNotAboveDiscountOrFractional_Then_IsInvalid(string minimum)
    {
        // Arrange
        var validator = new CreateCoupon.Command.Validator();

        // Act
        var result = validator.Validate(new CreateCoupon.Command
        {
            Code = "SUMMER10",
            DiscountAmount = 10,
            MinOrderAmount = decimal.Parse(minimum, CultureInfo.InvariantCulture)
        });

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(e => e.PropertyName == nameof(CreateCoupon.Command.MinOrderAmount));
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(-1, null)]
    [InlineData(null, 0)]
    [InlineData(5, 6)]   // more per customer than in total
    public void Validate_When_UseLimitsInvalid_Then_IsInvalid(int? maxUses, int? maxUsesPerUser)
    {
        // Arrange
        var validator = new CreateCoupon.Command.Validator();

        // Act
        var result = validator.Validate(new CreateCoupon.Command
        {
            Code = "SUMMER10",
            DiscountAmount = 10,
            MaxUses = maxUses,
            MaxUsesPerUser = maxUsesPerUser
        });

        // Assert
        result.IsValid.ShouldBeFalse();
    }

    [Fact]
    public void Validate_When_AllLimitsValid_Then_IsValid()
    {
        // Arrange
        var validator = new CreateCoupon.Command.Validator();

        // Act
        var result = validator.Validate(new CreateCoupon.Command
        {
            Code = "SUMMER10",
            DiscountAmount = 10,
            MinOrderAmount = 10.01m,
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(30),
            MaxUses = 5,
            MaxUsesPerUser = 5
        });

        // Assert
        result.IsValid.ShouldBeTrue();
    }
}
