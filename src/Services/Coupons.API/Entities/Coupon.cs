namespace Coupons.API.Entities;

public class Coupon : EntityBase<Guid>, IActivableEntity
{
    public required string Code { get; set; }

    public decimal DiscountAmount { get; set; }

    /// <summary>An inactive coupon is invisible to the public lookup, so carts can neither apply nor check out with it.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// The smallest cart subtotal the coupon applies to; <c>null</c> means no minimum. Checkout also
    /// refuses any discount that covers the whole subtotal, whatever this says.
    /// </summary>
    public decimal? MinOrderAmount { get; set; }

    /// <summary>When the coupon stops working, in UTC; <c>null</c> means it never expires.</summary>
    public DateTime? ExpiresAt { get; set; }

    /// <summary>How many checkouts may use the coupon in total; <c>null</c> means no limit.</summary>
    public int? MaxUses { get; set; }

    /// <summary>How many checkouts one shopper may use the coupon in; <c>null</c> means no limit.</summary>
    public int? MaxUsesPerUser { get; set; }

    /// <summary>Every checkout that used the coupon, including uses given back after a failed checkout.</summary>
    public virtual ICollection<CouponRedemption> Redemptions { get; set; } = [];
}
