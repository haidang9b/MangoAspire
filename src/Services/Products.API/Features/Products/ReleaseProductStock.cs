using Microsoft.EntityFrameworkCore;

namespace Products.API.Features.Products;

public class ReleaseProductStock
{
    public class Command : IIdentifiedCommand<bool>
    {
        public required Guid CorrelationId { get; init; }

        public required IEnumerable<StockItem> Items { get; init; }
        public Guid Id { get; set; }

        public bool CreateDefaultResponse()
        {
            return false;
        }

        public record StockItem(Guid ProductId, int Quantity);
    }

    public class Validator : AbstractValidator<Command>
    {
        public Validator()
        {
            RuleFor(x => x.CorrelationId).NotEmpty();
            RuleFor(x => x.Items).NotEmpty();
        }
    }

    internal class Handler(
        ProductDbContext dbContext,
        ILogger<Handler> logger
    ) : IRequestHandler<Command, ResultModel<bool>>
    {
        /// <summary>
        /// How many times the release is read, applied and saved when another transaction changed
        /// one of the products in between (an optimistic concurrency conflict on
        /// <see cref="Product.Version"/>). After the last attempt the conflict is rethrown, so the
        /// command is dead-lettered and not marked processed; there is no failure event for a release.
        /// </summary>
        internal const int MaxAttempts = 5;

        public async Task<ResultModel<bool>> HandleAsync(Command request, CancellationToken cancellationToken)
        {
            var itemsList = request.Items.ToList();
            var productIds = itemsList.Select(i => i.ProductId).ToList();
            var itemsDict = itemsList.ToDictionary(i => i.ProductId, i => i.Quantity);

            logger.LogInformation("Releasing stock for {Count} products", productIds.Count);

            for (var attempt = 1; ; attempt++)
            {
                // Batch query - single database call
                var products = await dbContext.Products
                    .Where(p => productIds.Contains(p.Id))
                    .ToListAsync(cancellationToken);

                // Release stock
                foreach (var product in products)
                {
                    if (itemsDict.TryGetValue(product.Id, out var quantity))
                    {
                        product.AvailableStock += quantity;
                    }
                }

                try
                {
                    await dbContext.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateConcurrencyException) when (attempt < MaxAttempts)
                {
                    logger.LogInformation("Stock release for {CorrelationId} conflicted on attempt {Attempt}; retrying on fresh stock",
                        request.CorrelationId, attempt);

                    // Detach so the next query materialises committed values instead of returning
                    // these tracked, already-incremented instances.
                    foreach (var product in products)
                    {
                        dbContext.Entry(product).State = EntityState.Detached;
                    }

                    // Every loser of a conflict retries at once and would collide again; jitter
                    // spreads them out. No row locks are held while waiting.
                    await Task.Delay(Random.Shared.Next(10, 30) * attempt, cancellationToken);
                    continue;
                }

                foreach (var product in products)
                {
                    logger.LogInformation("Released {Quantity} of product {ProductId}", itemsDict[product.Id], product.Id);
                }

                // Log missing products (non-blocking)
                var missingProducts = productIds.Except(products.Select(p => p.Id)).ToList();
                if (missingProducts.Any())
                {
                    logger.LogWarning("Products not found for release: {ProductIds}", string.Join(", ", missingProducts));
                }

                return ResultModel<bool>.Create(true);
            }
        }
    }
}
