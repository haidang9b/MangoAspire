using Mango.Events.Orders;
using Mango.Infrastructure.Outbox;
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
        IOutbox outbox,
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
                // own conflict retry, or a re-run of this handler on the same context. (TxBehavior
                // also clears the change tracker before each execution-strategy attempt.) Only
                // Product entries are detached, so nothing else pending is dropped.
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
                    return await FailAsync(request, $"Products not found: {missing}", cancellationToken);
                }

                // Check stock availability
                foreach (var product in products)
                {
                    var requiredQty = itemsDict[product.Id];
                    if (product.AvailableStock < requiredQty)
                    {
                        logger.LogWarning("Insufficient stock for product {ProductId}: required {Required}, available {Available}",
                            product.Id, requiredQty, product.AvailableStock);
                        return await FailAsync(request, $"Insufficient stock for {product.Name}", cancellationToken);
                    }
                }

                // Reserve stock
                foreach (var product in products)
                {
                    product.AvailableStock -= itemsDict[product.Id];
                }

                // The stock change is saved on its own, before any event is enqueued: a conflicting
                // attempt then has no outbox row to undo, and the event is built exactly once, for
                // the attempt that succeeded.
                try
                {
                    await dbContext.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateConcurrencyException ex)
                {
                    // Another checkout, a release or an admin edit wrote one of these products after
                    // we read it, so our stock figures are stale and nothing was saved. Detach the
                    // stale, already-decremented instances now as well: the give-up path below saves
                    // this same context to write the failure event, which would otherwise replay the
                    // stale write.
                    DetachTrackedProducts();

                    if (attempt == MaxAttempts)
                    {
                        logger.LogWarning(ex, "Stock reservation for {CorrelationId} still conflicted after {Attempts} attempts",
                            request.CorrelationId, attempt);
                        return await FailAsync(request, "Stock changed concurrently; reservation could not be applied", cancellationToken);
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

                // The event commits in TxBehavior's transaction with the stock change saved above;
                // the outbox relay publishes it afterwards.
                await outbox.EnqueueAsync(new StockReservedEvent(request.CorrelationId, Guid.Empty), cancellationToken);
                await dbContext.SaveChangesAsync(cancellationToken);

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
        /// No stock changed, so this saves the context itself to write the event to the outbox.
        /// </summary>
        private async Task<ResultModel<bool>> FailAsync(Command request, string reason, CancellationToken cancellationToken)
        {
            await outbox.EnqueueAsync(new StockReservationFailedEvent(
                request.CorrelationId,
                Guid.Empty,
                reason
            ), cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
            return ResultModel<bool>.Create(false, true, reason);
        }
    }
}
