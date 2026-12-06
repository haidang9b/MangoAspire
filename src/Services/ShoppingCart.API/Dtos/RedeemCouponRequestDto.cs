namespace ShoppingCart.API.Dtos;

/// <summary>Body of Coupons.API's <c>POST /api/coupon-redemptions</c>: count one checkout's use.</summary>
public class RedeemCouponRequestDto
{
    public required string Code { get; init; }

    public Guid CartId { get; init; }

    public decimal Subtotal { get; init; }
}
