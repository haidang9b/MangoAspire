namespace Coupons.API.Entities;

public class Coupon : EntityBase<Guid>, IActivableEntity
{
    public required string Code { get; set; }

    public decimal DiscountAmount { get; set; }

    /// <summary>An inactive coupon is invisible to the public lookup, so carts can neither apply nor check out with it.</summary>
    public bool IsActive { get; set; } = true;
}
