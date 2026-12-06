using Mango.Infrastructure;
using Mango.Infrastructure.ProcessedMessages;
using Microsoft.EntityFrameworkCore;

namespace Coupons.API.Data;

public class CouponDbContext : AppDbContextBase
{
    public CouponDbContext(DbContextOptions<CouponDbContext> options) : base(options)
    {
    }

    public virtual DbSet<Coupon> Coupons { get; set; }

    public virtual DbSet<CouponRedemption> CouponRedemptions { get; set; }

    /// <summary>Order cancellations already handled, so a redelivered one gives nothing back twice.</summary>
    public virtual DbSet<ProcessedMessage> ProcessedMessages { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CouponDbContext).Assembly);
        modelBuilder.ApplyProcessedMessageConfiguration();
    }
}
