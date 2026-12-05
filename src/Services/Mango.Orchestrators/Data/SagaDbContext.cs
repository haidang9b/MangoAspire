using Mango.Infrastructure;
using Mango.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Mango.Orchestrators.Data;

public class SagaDbContext : AppDbContextBase
{
    public SagaDbContext(DbContextOptions<SagaDbContext> options) : base(options)
    {
    }

    public DbSet<CheckoutSagaState> CheckoutSagaStates { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.ApplyOutboxConfiguration();
    }
}
