using Mango.Infrastructure.Sync;

namespace ShoppingCart.API.Entities;

/// <summary>
/// Local read-model of a Products.API product, kept in step by the sync framework
/// (<see cref="IntegrationHandlers.ProductSyncMapper"/>). Never written to by this service.
/// </summary>
public class Product : EntityBase<Guid>, ISyncReplica<Guid>
{
    public string Name { get; set; } = "";

    public decimal Price { get; set; }

    public string Description { get; set; } = "";

    public string CategoryName { get; set; } = "";

    public string ImageUrl { get; set; } = "";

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
    /// silently resurrect a deleted product.
    /// </summary>
    /// <remarks>
    /// Unlike ChatAgent's mirror there is no global query filter here: <c>CartDetails.Product</c>
    /// is a required navigation and filtering it would break the cart projection in
    /// <c>GetCartHandler</c>. Carts keep rendering a delisted product they already contain;
    /// what changes is that <c>UpsertCart</c> refuses to add one.
    /// </remarks>
    public bool IsDeleted { get; set; }
}
