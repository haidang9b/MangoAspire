using System.Text;
using ShoppingCart.API.Features.Carts.Checkout;

namespace ShoppingCart.API.Tests.Features.Carts;

public class CheckoutRequestValidatorTests
{
    private readonly CheckoutRequestValidator _validator = new();

    [Fact]
    public void Validate_When_CardDetailsPresent_Then_IsValid()
    {
        // Arrange
        var command = CreateCheckout(cardNumber: "4111111111111111", cvv: "123");

        // Act
        var result = _validator.Validate(command);

        // Assert
        result.IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData("", "123", "CheckoutRequestDto.CardNumber")]
    [InlineData("4111111111111111", "", "CheckoutRequestDto.CVV")]
    public void Validate_When_CardDetailMissing_Then_FailsOnThatField(string cardNumber, string cvv, string failingProperty)
    {
        // Arrange - checkout is the last place the card exists; Payments only receives a token.
        var command = CreateCheckout(cardNumber, cvv);

        // Act
        var result = _validator.Validate(command);

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(e => e.PropertyName == failingProperty);
    }

    [Fact]
    public void Validate_When_FirstNameContainsNul_Then_Fails()
    {
        // Arrange - Postgres text rejects NUL, so the Orders insert would fail after checkout and
        // leave the saga waiting for its timeout sweep.
        var command = WithField("FirstName", "Te\0st");

        // Act
        var result = _validator.Validate(command);

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(e => e.PropertyName == "CheckoutRequestDto.FirstName");
    }

    [Theory]
    [InlineData("\u0007")]
    [InlineData("\n")]
    [InlineData("\u007F")]
    [InlineData("\u0085")]
    public void Validate_When_PhoneContainsControlCharacter_Then_Fails(string controlCharacter)
    {
        // Arrange
        var command = WithField("Phone", $"09012{controlCharacter}34567");

        // Act
        var result = _validator.Validate(command);

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(e => e.PropertyName == "CheckoutRequestDto.Phone");
    }

    [Theory]
    [InlineData("LastName", "Us\0er")]
    [InlineData("Email", "te\u001Bst@user.com")]
    public void Validate_When_LastNameOrEmailContainsControlCharacter_Then_FailsOnThatField(string field, string value)
    {
        // Arrange
        var command = WithField(field, value);

        // Act
        var result = _validator.Validate(command);

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(e => e.PropertyName == $"CheckoutRequestDto.{field}");
    }

    [Theory]
    [InlineData("FirstName", 101)]
    [InlineData("LastName", 101)]
    [InlineData("Email", 257)]
    [InlineData("Phone", 33)]
    public void Validate_When_FieldExceedsMaxLength_Then_Fails(string field, int length)
    {
        // Arrange - Orders.API stores these in unbounded text columns, so the limits live here.
        const string domain = "@user.com";
        var value = field == "Email"
            ? new string('a', length - domain.Length) + domain
            : new string('1', length);
        var command = WithField(field, value);

        // Act
        var result = _validator.Validate(command);

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(e => e.PropertyName == $"CheckoutRequestDto.{field}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Validate_When_NamesHaveVietnameseDiacritics_Then_IsValid(bool decomposed)
    {
        // Arrange - combining marks (the decomposed form) are not control characters.
        var form = decomposed ? NormalizationForm.FormD : NormalizationForm.FormC;
        var command = WithField("FirstName", "Nguyễn Thị".Normalize(form));
        command.CheckoutRequestDto.LastName = "Ánh Dương".Normalize(form);

        // Act
        var result = _validator.Validate(command);

        // Assert
        result.IsValid.ShouldBeTrue();
    }

    private static CheckoutDto WithField(string field, string value)
    {
        var command = CreateCheckout(cardNumber: "4111111111111111", cvv: "123");
        typeof(CheckoutRequestDto).GetProperty(field)!.SetValue(command.CheckoutRequestDto, value);
        return command;
    }

    private static CheckoutDto CreateCheckout(string cardNumber, string cvv) => new()
    {
        CheckoutRequestDto = new CheckoutRequestDto
        {
            FirstName = "Test",
            LastName = "User",
            Email = "test@user.com",
            Phone = "1234567890",
            CardNumber = cardNumber,
            CVV = cvv,
            ExpiryMonthYear = "12/30"
        }
    };
}
