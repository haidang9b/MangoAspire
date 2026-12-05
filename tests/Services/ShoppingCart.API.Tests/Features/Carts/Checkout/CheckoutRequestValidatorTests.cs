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
