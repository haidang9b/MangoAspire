using Mango.Infrastructure.Sync;

namespace ChatAgent.App.Data.Entities;

/// <summary>
/// Local read-model of a Products.API <c>catalog_types</c> row, kept in step by the sync
/// framework (<see cref="IntegrationHandlers.CatalogTypeSyncMapper"/>). Never written to by this service.
/// </summary>
public class ProductCategory : ISyncReplica<int>
{
    public int Id { get; set; }
    public string Name { get; set; } = "";

    /// <summary>When this row was last written from a sync event — a local processing time.</summary>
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

    /// <inheritdoc cref="Product.IsDeleted"/>
    public bool IsDeleted { get; set; }
}
