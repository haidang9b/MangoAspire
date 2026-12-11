using ChatAgent.App.Data.Entities;
using ChatAgent.App.Data.Enums;
using ChatAgent.App.Guards.Input;
using Mango.Events.Catalog;
using Mango.Infrastructure.Sync;

namespace ChatAgent.App.IntegrationHandlers;

/// <summary>
/// Copies a product published by Products.API onto the local read-model and keeps its retrieval
/// index entry in step. The index change is staged on the same context, so the sync handler's single
/// save commits the row and its entry together: the agent never sees a product with no searchable
/// text, or the reverse.
/// </summary>
/// <remarks>
/// The sync handler has already set the key and <see cref="Product.IsDeleted"/>; it sets the epoch and
/// revision and saves afterwards. A tombstone keeps the delete's last state but leaves the index.
/// </remarks>
public class ProductSyncMapper(IVectorIndexer vectorIndexer, ILogger<ProductSyncMapper> logger)
    : ISyncMapper<ProductData, Product>
{
    public async Task ApplyAsync(ProductData data, Product replica, bool isNew, CancellationToken cancellationToken)
    {
        replica.Name = data.Name;
        replica.Description = data.Description;
        replica.CategoryName = data.CategoryName;
        replica.ImageUrl = data.ImageUrl;
        replica.Price = data.Price;
        replica.CatalogTypeId = data.CatalogTypeId;
        replica.AvailableStock = data.AvailableStock;
        replica.UpdatedAt = DateTime.UtcNow;

        // Product text is authored in another service, so it is untrusted here. The row still
        // replicates either way: letting upstream text decide whether a product appears would
        // hand an attacker a way to remove a competitor's dish from the menu by poisoning it.
        replica.ContentFlagged = PromptSecurityScanner.IsSuspicious($"{data.Name}\n{data.Description}");

        if (replica.IsDeleted)
        {
            await vectorIndexer.RemoveAsync(VectorSourceType.Product, replica.Id.ToString(), cancellationToken);
            return;
        }

        if (replica.ContentFlagged)
        {
            logger.LogWarning(
                "Product {ProductId} carries text matching the injection scanner; replicated with its "
                    + "description withheld from the agent.",
                replica.Id);
        }

        await vectorIndexer.UpsertAsync(
            VectorSourceType.Product,
            replica.Id.ToString(),
            BuildSearchableText(replica),
            new
            {
                replica.Name,
                replica.CategoryName,
                replica.Price,
                replica.ImageUrl,
            },
            cancellationToken);
    }

    /// <summary>
    /// Name and category lead so that both the embedding and the tsvector weight them
    /// ahead of the long-tail description text.
    /// </summary>
    /// <remarks>
    /// Stock is deliberately not part of this. <see cref="VectorIndexer"/> nulls a document's
    /// embedding whenever its content changes, so including a value the checkout saga rewrites on
    /// every purchase would mean an embedding call per order — and a window after each one where
    /// the dish is missing from semantic search entirely. It would also buy nothing: nobody
    /// searches for "dishes with seven left".
    /// </remarks>
    private static string BuildSearchableText(Product product)
        => $"{product.Name}\nCategory: {product.CategoryName}\n{product.Description}";
}
