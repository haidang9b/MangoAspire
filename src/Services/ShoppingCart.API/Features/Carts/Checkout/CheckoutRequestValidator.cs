namespace ShoppingCart.API.Features.Carts.Checkout;

public class CheckoutRequestValidator : AbstractValidator<CheckoutDto>
{
    // Orders.API stores these in unbounded text columns, so the limits live here: long enough for
    // any real name or address, and a phone number with spacing and a country code.
    private const int NameMaxLength = 100;
    private const int EmailMaxLength = 256;
    private const int PhoneMaxLength = 32;

    private const string ControlCharactersMessage = "{PropertyName} must not contain control characters.";

    public CheckoutRequestValidator()
    {
        RuleFor(x => x.CheckoutRequestDto.FirstName).NotEmpty().MaximumLength(NameMaxLength)
            .Must(HaveNoControlCharacters).WithMessage(ControlCharactersMessage);
        RuleFor(x => x.CheckoutRequestDto.LastName).NotEmpty().MaximumLength(NameMaxLength)
            .Must(HaveNoControlCharacters).WithMessage(ControlCharactersMessage);
        RuleFor(x => x.CheckoutRequestDto.Email).NotEmpty().MaximumLength(EmailMaxLength).EmailAddress()
            .Must(HaveNoControlCharacters).WithMessage(ControlCharactersMessage);
        RuleFor(x => x.CheckoutRequestDto.Phone).NotEmpty().MaximumLength(PhoneMaxLength)
            .Must(HaveNoControlCharacters).WithMessage(ControlCharactersMessage);
        // Checked here because this is the last place the card exists: Payments only sees a token.
        RuleFor(x => x.CheckoutRequestDto.CardNumber).NotEmpty();
        RuleFor(x => x.CheckoutRequestDto.CVV).NotEmpty();
    }

    // These values travel on CartCheckedOutEvent into the Orders insert. Postgres text rejects a NUL,
    // so one accepted here fails that insert and leaves the saga waiting for its timeout sweep.
    // char.IsControl covers NUL, the rest of C0 and C1, tabs and line breaks.
    private static bool HaveNoControlCharacters(string? value) => value is null || !value.Any(char.IsControl);
}
