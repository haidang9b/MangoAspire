namespace Orders.API.Entities;

public class OrderHeader : EntityBase<Guid>
{
    public required string UserId { get; set; }

    /// <summary>
    /// The ShoppingCart cart that checked out. Sent back on <c>OrderCancelledEvent</c> so Coupons.API
    /// can give that checkout's coupon use back; null on orders from before BUG-COUPON-001.
    /// </summary>
    public Guid? CartId { get; set; }

    public required string CouponCode { get; set; }

    public decimal OrderTotal { get; set; }

    public decimal DiscountTotal { get; set; }

    public required string FirstName { get; set; }

    public required string LastName { get; set; }

    public DateTime PickupDate { get; set; }

    public DateTime OrderTime { get; set; }

    public string? Phone { get; set; }

    public required string Email { get; set; }

    /// <summary>Last four digits of the card, for display only. The card itself is never stored.</summary>
    public string? CardLast4 { get; set; }

    public int CartTotalItems { get; set; }

    public virtual ICollection<OrderDetails> OrderDetails { get; set; } = [];

    public bool PaymentStatus { get; set; }

    public OrderStatus Status { get; set; }

    public string? CancelReason { get; set; }
}
