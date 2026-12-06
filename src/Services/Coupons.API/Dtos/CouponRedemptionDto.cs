namespace Coupons.API.Dtos;

/// <summary>A counted use: the coupon's stored code and the discount checkout subtracts.</summary>
public record CouponRedemptionDto
{
    public required string Code { get; init; }

    public decimal DiscountAmount { get; init; }
}
