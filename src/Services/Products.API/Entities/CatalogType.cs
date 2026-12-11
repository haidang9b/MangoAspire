using Mango.Events.Catalog;
using Mango.Infrastructure.Sync;

namespace Products.API.Entities;

/// <remarks>
/// A sync source. Catalog types change only through <c>HasData</c> migrations, so in practice they are
/// published by snapshots.
/// </remarks>
public class CatalogType : EntityBase<int>, ISyncSource<CatalogTypeData>
{
    public required string Type { get; set; }

    /// <inheritdoc />
    public long Revision { get; set; }

    /// <inheritdoc />
    public bool IsDeleted { get; set; }

    /// <inheritdoc />
    public CatalogTypeData ToSyncData() => new(Id, Type);
}
