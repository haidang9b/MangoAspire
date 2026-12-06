using Refit;
using ShoppingCart.API.Dtos;

namespace ShoppingCart.API.Services;

public interface ICouponsApi
{
    [Get("/api/coupons/{couponCode}")]
    Task<ResultModel<CouponDto>> GetCouponAsync(string couponCode, CancellationToken cancellationToken);

    /// <summary>
    /// Checks every coupon rule against the cart and counts the use (once per cart). Refuses with
    /// 400 and a <c>ResultModel</c> whose <c>errorMessage</c> says why.
    /// </summary>
    [Post("/api/coupon-redemptions")]
    Task<ResultModel<CouponRedemptionDto>> RedeemCouponAsync([Body] RedeemCouponRequestDto request, CancellationToken cancellationToken);
}
