using Mango.Events.Orders;
using Microsoft.EntityFrameworkCore;

namespace Products.API.Features.Products;

public class ReserveProductStock
{
    public class Command : IIdentifiedCommand<bool>
    {
        public required Guid CorrelationId { get; init; }

        public required IEnumerable<StockItem> Items { get; init; }

        public record StockItem(Guid ProductId, int Quantity);

        public Guid Id { get; set; }

        public bool CreateDefaultResponse()
        {
            return false;
        }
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
        IEventBus eventBus,
        ILogger<Handler> logger
    ) : IRequestHandler<Command, ResultModel<bool>>
    {
        /// <summary>
        /// How many times the reservation is read, checked and saved when another transaction
        /// changed one of the products in between (an optimistic concurrency conflict on
        /// <see cref="Product.Version"/>). Each attempt re-reads committed stock.
        /// </summary>
        internal const int MaxAttempts = 5;

        public async Task<ResultModel<bool>> HandleAsync(Command request, CancellationToken cancellationToken)
        {
            var itemsList = request.Items.ToList();
            var productIds = itemsList.Select(i => i.ProductId).ToList();
            var itemsDict = itemsList.ToDictionary(i => i.ProductId, i => i.Quantity);

            logger.LogInformation("Reserving stock for {Count} products", productIds.Count);

            for (var attempt = 1; ; attempt++)
            {
                // Start every attempt from committed values. A tracked product would be returned
                // as-is by the query below, already decremented, if a previous run left it: our
                // own conflict retry, or EnableRetryOnFailure re-running TxBehavior's block on this
                // same context after a transient failure. Only Product entries are detached; nothing
                // else is pending at this point (IdentifiedBehavior only reads before the handler).
                DetachTrackedProducts();

                // Batch query - single database call
                var products = await dbContext.Products
                    .Where(p => productIds.Contains(p.Id))
                    .ToListAsync(cancellationToken);

                // Check all products exist
                var missingProducts = productIds.Except(products.Select(p => p.Id)).ToList();
                if (missingProducts.Any())
                {
                    var missing = string.Join(", ", missingProducts);
                    logger.LogWarning("Products not found: {ProductIds}", missing);
                    return await FailAsync(request, $"Products not found: {missing}");
                }

                // Check stock availability
                foreach (var product in products)
                {
                    var requiredQty = itemsDict[product.Id];
                    if (product.AvailableStock < requiredQty)
                    {
                        logger.LogWarning("Insufficient stock for product {ProductId}: required {Required}, available {Available}",
                            product.Id, requiredQty, product.AvailableStock);
                        return await FailAsync(request, $"Insufficient stock for {product.Name}");
                    }
                }

                // Reserve stock
                foreach (var product in products)
                {
                    product.AvailableStock -= itemsDict[product.Id];
                }

                try
                {
                    await dbContext.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateConcurrencyException ex)
                {
                    // Another checkout, a release or an admin edit wrote one of these products after
                    // we read it, so our stock figures are stale and nothing was saved. Detach the
                    // stale, already-decremented instances now as well: on the give-up path below,
                    // IdentifiedBehavior saves this same context after the handler returns, which
                    // would otherwise replay the stale write outside the transaction.
                    DetachTrackedProducts();

                    if (attempt == MaxAttempts)
                    {
                        logger.LogWarning(ex, "Stock reservation for {CorrelationId} still conflicted after {Attempts} attempts",
                            request.CorrelationId, attempt);
                        return await FailAsync(request, "Stock changed concurrently; reservation could not be applied");
                    }

                    logger.LogInformation("Stock reservation for {CorrelationId} conflicted on attempt {Attempt}; retrying on fresh stock",
                        request.CorrelationId, attempt);

                    // Every loser of a conflict retries at once and would collide again; jitter
                    // spreads them out. No row locks are held while waiting.
                    await Task.Delay(Random.Shared.Next(10, 30) * attempt, cancellationToken);
                    continue;
                }

                foreach (var product in products)
                {
                    logger.LogInformation("Reserved {Quantity} of product {ProductId}", itemsDict[product.Id], product.Id);
                }

                await eventBus.PublishAsync(new StockReservedEvent(request.CorrelationId, Guid.Empty));

                return ResultModel<bool>.Create(true);
            }
        }

        private void DetachTrackedProducts()
        {
            foreach (var entry in dbContext.ChangeTracker.Entries<Product>().ToList())
            {
                entry.State = EntityState.Detached;
            }
        }

        /// <summary>
        /// Tells the saga the reservation failed so it compensates (cancels the order). Returned
        /// rather than thrown: a throw would dead-letter the command and the saga would never hear.
        /// </summary>
        private async Task<ResultModel<bool>> FailAsync(Command request, string reason)
        {
            await eventBus.PublishAsync(new StockReservationFailedEvent(
                request.CorrelationId,
                Guid.Empty,
                reason
            ));
            return ResultModel<bool>.Create(false, true, reason);
        }
    }
}
