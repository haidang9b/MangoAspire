using Mango.Infrastructure;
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

        modelBuilder.Entity<CheckoutSagaState>(saga =>
        {
            // xmin changes on every row update: a stale save throws DbUpdateConcurrencyException.
            saga.Property(s => s.Version).IsRowVersion();

            // A redelivered CartCheckedOutEvent cannot start a second saga.
            saga.HasIndex(s => s.SourceEventId).IsUnique();

            // At most one unfinished saga per cart: a double-submitted checkout cannot start a
            // second one, while a new checkout after a failed saga still can.
            var terminal = string.Join(", ", CheckoutSagaState.TerminalStatuses.Select(status => (int)status));
            saga.HasIndex(s => s.CartId)
                .IsUnique()
                .HasFilter($"status_id NOT IN ({terminal})");
        });
    }
}
