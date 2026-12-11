using Mango.Infrastructure.Sync;

namespace ChatAgent.App.Data.Entities;

/// <summary>
/// Local read-model of a Products.API product, kept in step by the sync framework
/// (<see cref="IntegrationHandlers.ProductSyncMapper"/>). Never written to by this service.
/// </summary>
public class Product : ISyncReplica<Guid>
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string CategoryName { get; set; } = "";
    public string ImageUrl { get; set; } = "";
    public decimal Price { get; set; }
    public int? CatalogTypeId { get; set; }

    /// <summary>
    /// Units available upstream at the revision this row reflects.
    /// </summary>
    /// <remarks>
    /// Null means "no event has carried a stock value yet": a row filled by the old CDC feed
    /// before the column joined its capture list, and not synced since. That is not the same as
    /// zero, and the difference matters: reporting an unknown as "out of stock" is a false claim
    /// about every dish on the menu.
    /// </remarks>
    public int? AvailableStock { get; set; }

    /// <summary>
    /// Set when the replicated name or description tripped the injection scanner.
    /// </summary>
    /// <remarks>
    /// Product text is authored in another service and is therefore untrusted. The row still
    /// replicates when this is set — upstream text must never decide whether replication happens,
    /// or an attacker could hide a product by poisoning it — but read paths omit the description
    /// so the suspect text is not handed to the model as menu copy.
    /// </remarks>
    public bool ContentFlagged { get; set; }

    /// <summary>When this row was last written from a sync event — a local processing time.</summary>
    /// <remarks>Wall clock at write time, so it must never be used to order events; that is
    /// what <see cref="SourceEpoch"/> and <see cref="SourceRevision"/> are for.</remarks>
    public DateTime UpdatedAt { get; set; }

    /// <summary>Unused since REFACTOR-CDC-001; replaced by <see cref="SourceRevision"/>.</summary>
    [Obsolete("Unused since REFACTOR-CDC-001; dropped by REFACTOR-CDC-002.")]
    public long? SourceLsn { get; set; }

    /// <summary>Unused since REFACTOR-CDC-001.</summary>
    [Obsolete("Unused since REFACTOR-CDC-001; dropped by REFACTOR-CDC-002.")]
    public DateTime? SourceTimestamp { get; set; }

    /// <inheritdoc />
    public Guid? SourceEpoch { get; set; }

    /// <inheritdoc />
    public long? SourceRevision { get; set; }

    /// <summary>
    /// Tombstone for an upstream delete. The row is kept rather than removed so that its
    /// <see cref="SourceRevision"/> survives: otherwise an older event delivered late would
    /// silently resurrect a deleted product. A global query filter hides these from every read path.
    /// </summary>
    public bool IsDeleted { get; set; }
}
