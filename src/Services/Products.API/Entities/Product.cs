using Mango.Events.Catalog;
using Mango.Infrastructure.Sync;

namespace Products.API.Entities;

/// <remarks>
/// A sync source: every tracked save publishes a <see cref="EventBus.Events.SyncEvent{TData}"/> of
/// <see cref="ProductData"/> through the outbox, and a delete is a soft delete.
/// </remarks>
public class Product : EntityBase<Guid>, ISyncSource<ProductData>
{
    public required string Name { get; set; }

    public decimal Price { get; set; }

    public required string Description { get; set; }

    public required string CategoryName { get; set; }

    public required string ImageUrl { get; set; }

    public int AvailableStock { get; set; }

    public int? CatalogTypeId { get; set; }

    public int? CatalogBrandId { get; set; }

    public virtual CatalogType? CatalogType { get; set; }

    public virtual CatalogBrand? CatalogBrand { get; set; }

    /// <summary>
    /// Optimistic concurrency token, mapped to PostgreSQL's <c>xmin</c> system column (see
    /// <c>ProductConfiguration</c>). Every update and delete checks it, so two writers that read the
    /// same stock cannot both save; the loser gets a <c>DbUpdateConcurrencyException</c>.
    /// </summary>
    public uint Version { get; set; }

    /// <inheritdoc />
    public long Revision { get; set; }

    /// <inheritdoc />
    public bool IsDeleted { get; set; }

    /// <inheritdoc />
    public ProductData ToSyncData()
        => new(Id, Name, Price, Description, CategoryName, ImageUrl, CatalogTypeId, AvailableStock);
}
