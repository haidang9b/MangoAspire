using Mango.Core.Auth;
using Mango.Core.Exceptions;
using Microsoft.EntityFrameworkCore;
using Refit;
using ShoppingCart.API.Dtos;
using ShoppingCart.API.Services;

namespace ShoppingCart.API.Features.Carts;

public class ApplyCoupon
{
    /// <summary>
    /// Deliberately not an <see cref="ICommand{T}"/>, like the checkout: the handler calls Coupons.API
    /// and then saves once, so <c>TxBehavior</c>'s transaction would only hold a connection idle
    /// across the HTTP call. The validator still runs.
    /// </summary>
    public class Command : IRequest<ResultModel<bool>>
    {
        public required string CouponCode { get; init; }
    }

    public class Validator : AbstractValidator<Command>
    {
        public Validator()
        {
            RuleFor(x => x.CouponCode).NotEmpty().MaximumLength(50);
        }
    }

    internal class Handler(
        ShoppingCartDbContext dbContext,
        ICouponsApi couponsApi,
        ICurrentUserContext currentUser) : IRequestHandler<Command, ResultModel<bool>>
    {
        public async Task<ResultModel<bool>> HandleAsync(Command request, CancellationToken cancellationToken)
        {
            var cartHeader = await dbContext.CartHeaders
                .FirstOrDefaultAsync(h => h.UserId == currentUser.UserId, cancellationToken)
                ?? throw new DataVerificationException("Cart not found");

            var coupon = await GetCouponAsync(request.CouponCode, cancellationToken);

            // Coupons.API answers 200 with a null payload for a code it does not know, so a call
            // that did not throw is not evidence the coupon exists. Any string used to be stored
            // verbatim and only questioned at checkout.
            if (coupon?.Data is null)
            {
                throw new DataVerificationException($"Coupon '{request.CouponCode}' is not valid.");
            }

            // The canonical code from the source, so casing cannot drift from what checkout looks up.
            cartHeader.CouponCode = coupon.Data.Code;
            dbContext.CartHeaders.Update(cartHeader);

            await dbContext.SaveChangesAsync(cancellationToken);
            return ResultModel<bool>.Create(true);
        }

        private async Task<ResultModel<CouponDto>?> GetCouponAsync(string couponCode, CancellationToken cancellationToken)
        {
            try
            {
                return await couponsApi.GetCouponAsync(couponCode, cancellationToken);
            }
            catch (ApiException ex)
            {
                // Fail closed. Applying only records an intent and checkout re-verifies, but
                // treating an unreachable coupon service as "probably fine" reopens exactly the
                // hole this check exists to close.
                throw new DataVerificationException("Could not verify that coupon right now.", ex);
            }
        }
    }
}
