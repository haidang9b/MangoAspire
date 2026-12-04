namespace ShoppingCart.API.Features.Carts.Checkout;

public class CheckoutRequestValidator : AbstractValidator<CheckoutDto>
{
    public CheckoutRequestValidator()
    {
        RuleFor(x => x.CheckoutRequestDto.FirstName).NotEmpty();
        RuleFor(x => x.CheckoutRequestDto.LastName).NotEmpty();
        RuleFor(x => x.CheckoutRequestDto.Email).NotEmpty().EmailAddress();
        RuleFor(x => x.CheckoutRequestDto.Phone).NotEmpty();
        // Checked here because this is the last place the card exists: Payments only sees a token.
        RuleFor(x => x.CheckoutRequestDto.CardNumber).NotEmpty();
        RuleFor(x => x.CheckoutRequestDto.CVV).NotEmpty();
    }
}

