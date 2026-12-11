using Mango.Events.Catalog;
using Mango.Infrastructure.Sync;

namespace ShoppingCart.API.IntegrationHandlers;

/// <summary>
/// Copies a product published by Products.API onto the local read-model. The sync handler sets the
/// key and the sync columns (epoch, revision, tombstone) and saves.
/// </summary>
public class ProductSyncMapper : ISyncMapper<ProductData, Product>
{
    public Task ApplyAsync(ProductData data, Product replica, bool isNew, CancellationToken cancellationToken)
    {
        replica.Name = data.Name;
        replica.Price = data.Price;
        replica.Description = data.Description;
        replica.CategoryName = data.CategoryName;
        replica.ImageUrl = data.ImageUrl;

        return Task.CompletedTask;
    }
}
