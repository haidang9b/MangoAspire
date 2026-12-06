namespace Coupons.API.Entities;

/// <summary>
/// One checkout's use of a coupon. Counted toward the limits while <see cref="ReleasedAt"/> is null;
/// given back (released) when the checkout's order is cancelled. Unique per coupon and cart, so a
/// retried or double-submitted checkout of the same cart is one use.
/// </summary>
public class CouponRedemption : EntityBase<Guid>
{
    public Guid CouponId { get; set; }

    public virtual Coupon? Coupon { get; set; }

    /// <summary>The shopper: the token's subject, the same id ShoppingCart keys the cart by.</summary>
    public required string UserId { get; set; }

    /// <summary>The ShoppingCart cart that checked out; Orders carries it back on cancellation.</summary>
    public Guid CartId { get; set; }

    /// <summary>When the use was (last) counted, in UTC.</summary>
    public DateTime RedeemedAt { get; set; }

    /// <summary>When the use was given back, in UTC; <c>null</c> while it counts.</summary>
    public DateTime? ReleasedAt { get; set; }
}
