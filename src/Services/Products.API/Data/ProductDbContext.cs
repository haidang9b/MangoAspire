using Mango.Infrastructure;
using Mango.Infrastructure.Outbox;
using Mango.Infrastructure.ProcessedMessages;
using Mango.Infrastructure.Sync;
using Microsoft.EntityFrameworkCore;

namespace Products.API.Data;

public class ProductDbContext : AppDbContextBase
{
    public ProductDbContext(DbContextOptions<ProductDbContext> options) : base(options)
    {
    }

    public DbSet<Product> Products { get; set; }

    public DbSet<CatalogBrand> CatalogBrands { get; set; }

    public DbSet<CatalogType> CatalogTypes { get; set; }

    /// <summary>
    /// Store-wide typed settings, such as the reorder threshold.
    /// </summary>
    public DbSet<Setting> Settings { get; set; }

    /// <summary>
    /// Debezium's signal table. Written to in order to request an incremental snapshot, which
    /// re-emits a table's rows into the CDC stream so consumers can backfill.
    /// </summary>
    [Obsolete("Unused since REFACTOR-CDC-001; dropped by REFACTOR-CDC-002.")]
    public DbSet<DebeziumSignal> DebeziumSignals { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ProductDbContext).Assembly);
        modelBuilder.ApplyProcessedMessageConfiguration();
        modelBuilder.ApplyOutboxConfiguration();

        // Last, once every entity is configured: products and catalog types get revision,
        // is_deleted and the soft-delete filter, and sync_epoch is mapped.
        modelBuilder.ApplySyncSourceConfiguration();
    }
}
