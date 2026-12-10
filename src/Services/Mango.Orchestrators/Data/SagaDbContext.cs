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

        modelBuilder.Entity<CheckoutSagaState>(saga =>
        {
            // xmin changes on every row update: a stale save throws DbUpdateConcurrencyException.
            saga.Property(s => s.Version).IsRowVersion();

            // A redelivered CartCheckedOutEvent cannot start a second saga.
            saga.HasIndex(s => s.SourceEventId).IsUnique();

            // At most one running or completed saga per cart: a double-submitted checkout cannot
            // start a second one, while a retry after a failed saga still can. Rows from before
            // REL-SAGA-001 (no source event id) are left out, so existing data never blocks the index.
            var failed = string.Join(", ", CheckoutSagaState.FailedStatuses.Select(status => (int)status));
            saga.HasIndex(s => s.CartId)
                .IsUnique()
                .HasFilter($"status_id NOT IN ({failed}) AND source_event_id IS NOT NULL");

            // TryStartAsync's duplicate check looks a cart up by cart_id alone (legacy rows count
            // too), so it cannot use the partial index above. A second index on the same column must
            // be named, and the snake-case convention would still rename it to the default
            // (ix_checkout_saga_states_cart_id1) without the explicit database name.
            const string cartLookupIndex = "ix_checkout_saga_states_cart_id_lookup";
            saga.HasIndex(s => s.CartId, cartLookupIndex).HasDatabaseName(cartLookupIndex);

            // The timeout sweeper (status + last update, oldest first, every minute) and the
            // checkout-health counts per status.
            saga.HasIndex(s => new { s.StatusId, s.UpdatedDate });
        });

        modelBuilder.ApplyOutboxConfiguration();
    }
}
