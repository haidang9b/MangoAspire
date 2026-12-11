using ChatAgent.App.Data.Entities;
using ChatAgent.App.Data.Enums;
using Mango.Events.Catalog;
using Mango.Infrastructure.Sync;

namespace ChatAgent.App.IntegrationHandlers;

/// <summary>
/// Copies a Products.API catalog type onto the local product-category read-model and keeps its
/// retrieval index entry in step, staged for the sync handler's single save.
/// </summary>
/// <remarks>
/// The sync handler has already set the key and <see cref="ProductCategory.IsDeleted"/>; it sets the
/// epoch and revision and saves afterwards. A tombstone leaves the index.
/// </remarks>
public class CatalogTypeSyncMapper(IVectorIndexer vectorIndexer) : ISyncMapper<CatalogTypeData, ProductCategory>
{
    public async Task ApplyAsync(CatalogTypeData data, ProductCategory replica, bool isNew, CancellationToken cancellationToken)
    {
        // Upstream column is `type`; surfaced locally as the category name.
        replica.Name = data.Type;
        replica.UpdatedAt = DateTime.UtcNow;

        if (replica.IsDeleted)
        {
            await vectorIndexer.RemoveAsync(VectorSourceType.ProductCategory, replica.Id.ToString(), cancellationToken);
            return;
        }

        await vectorIndexer.UpsertAsync(
            VectorSourceType.ProductCategory,
            replica.Id.ToString(),
            $"Menu category: {replica.Name}",
            new { replica.Name },
            cancellationToken);
    }
}
