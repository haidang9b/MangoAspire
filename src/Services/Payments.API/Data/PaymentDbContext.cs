using Mango.Infrastructure;
using Mango.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using Payments.API.Entities;

namespace Payments.API.Data;

public class PaymentDbContext : AppDbContextBase
{
    public PaymentDbContext(DbContextOptions<PaymentDbContext> options) : base(options)
    {
    }

    /// <summary>One row per checkout; see <see cref="Payment"/>.</summary>
    public DbSet<Payment> Payments { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PaymentDbContext).Assembly);
        modelBuilder.ApplyOutboxConfiguration();
    }
}
