using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Coupons.API.Data.EntityTypeConfigurations;

public class CouponRedemptionConfiguration : IEntityTypeConfiguration<CouponRedemption>
{
    public void Configure(EntityTypeBuilder<CouponRedemption> builder)
    {
        builder.HasOne(x => x.Coupon)
            .WithMany(x => x.Redemptions)
            .HasForeignKey(x => x.CouponId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Property(x => x.UserId)
            .IsRequired()
            .HasMaxLength(450);

        // One use per cart: an HTTP retry or a double-submitted checkout of the same cart finds this
        // row instead of counting a second use.
        builder.HasIndex(x => new { x.CouponId, x.CartId }).IsUnique();

        // The per-shopper count.
        builder.HasIndex(x => new { x.CouponId, x.UserId });

        // The total count of uses still held, which RedeemCoupon runs under the coupon's row lock:
        // only live uses are in this index, so the count reads it alone instead of every use ever
        // counted for the coupon.
        builder.HasIndex(x => x.CouponId).HasFilter("released_at IS NULL");
    }
}
