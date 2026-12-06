using Mango.Infrastructure;
using Mango.Infrastructure.Outbox;
using Mango.Infrastructure.ProcessedMessages;
using Microsoft.EntityFrameworkCore;

namespace ShoppingCart.API.Data;

public class ShoppingCartDbContext : AppDbContextBase
{
    public ShoppingCartDbContext(DbContextOptions<ShoppingCartDbContext> options) : base(options)
    {
    }

    public DbSet<Product> Products { get; set; }

    public DbSet<CartHeader> CartHeaders { get; set; }

    public DbSet<CartDetails> CartDetails { get; set; }

    /// <summary>
    /// How far this service has read into each replayable CDC stream. Delete a row to replay
    /// that stream from the beginning.
    /// </summary>
    public DbSet<CdcStreamOffset> CdcStreamOffsets { get; set; }

    /// <summary>Ids of broker messages already handled (RestoreCart), checked by IdentifiedBehavior.</summary>
    public DbSet<ProcessedMessage> ProcessedMessages { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ShoppingCartDbContext).Assembly);

        // One cart per user. Every cart query filters by user_id, and the unique constraint is what
        // stops two concurrent first add-to-cart requests from creating two carts (see UpsertCart).
        modelBuilder.Entity<CartHeader>()
            .HasIndex(x => x.UserId)
            .IsUnique();

        modelBuilder.Entity<CdcStreamOffset>(entity =>
        {
            entity.HasKey(x => x.StreamName);
            entity.Property(x => x.StreamName).HasMaxLength(255);
            entity.Property(x => x.UpdatedAt).IsRequired();
        });

        modelBuilder.ApplyOutboxConfiguration();

        // Commands replayed from the broker (RestoreCart) run once: see IdentifiedBehavior.
        modelBuilder.ApplyProcessedMessageConfiguration();
    }
}
