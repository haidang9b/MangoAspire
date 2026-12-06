namespace ShoppingCart.API.Dtos;

/// <summary>A coupon use Coupons.API counted: the stored code and the discount to subtract.</summary>
public class CouponRedemptionDto
{
    public required string Code { get; set; }

    public decimal DiscountAmount { get; set; }
}
