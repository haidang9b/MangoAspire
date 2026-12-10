using Mango.RestApis.Requests;

namespace ShoppingCart.API.Features.Carts.Checkout;

/// <summary>
/// Deliberately not an <see cref="ICommand{T}"/>: <c>TxBehavior</c> would open a transaction before
/// the handler and hold the connection idle in it during the Coupons.API call. The handler saves once,
/// and that single <c>SaveChangesAsync</c> is atomic on its own (cart delete and outbox row together).
/// The validator still runs.
/// </summary>
public class CheckoutDto : IRequest<ResultModel<bool>>
{
    public required CheckoutRequestDto CheckoutRequestDto { get; set; }
}
