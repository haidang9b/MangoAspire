namespace Coupons.API.Dtos;

public record CouponDto
{
    public Guid Id { get; set; }

    public required string Code { get; set; }

    public decimal DiscountAmount { get; set; }

    public bool IsActive { get; set; }

    /// <summary>The smallest cart subtotal the coupon applies to; <c>null</c> means no minimum.</summary>
    public decimal? MinOrderAmount { get; set; }

    /// <summary>When the coupon stops working, in UTC; <c>null</c> means never.</summary>
    public DateTime? ExpiresAt { get; set; }

    /// <summary>Admin list only: the total use limit; <c>null</c> means none (or not shown).</summary>
    public int? MaxUses { get; set; }

    /// <summary>Admin list only: the per-shopper use limit; <c>null</c> means none (or not shown).</summary>
    public int? MaxUsesPerUser { get; set; }

    /// <summary>Admin list only: uses counted now (given-back uses excluded); <c>null</c> on the public lookup.</summary>
    public int? UsedCount { get; set; }
}
