using Mango.Events.Orders;
using Mango.Infrastructure.Outbox;
using Mango.Infrastructure.Sync;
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
            // Without a CorrelationId there is no saga to tell. Bad items (none, or a quantity of
            // zero or less) are declined by the handler with StockReservationFailedEvent instead: a
            // validation failure dead-letters the command and the saga never hears back.
            RuleFor(x => x.CorrelationId).NotEmpty();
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

        /// <summary>
        /// Savepoint taken before each attempt's stock save, inside <c>TxBehavior</c>'s transaction.
        /// </summary>
        private const string StockSavepoint = "reserve_product_stock";

        public async Task<ResultModel<bool>> HandleAsync(Command request, CancellationToken cancellationToken)
        {
            // A null list from a malformed message is declined like an empty one, not thrown.
            var itemsList = (request.Items ?? []).ToList();

            if (itemsList.Count == 0)
            {
                logger.LogWarning("Stock reservation for {CorrelationId} lists no items", request.CorrelationId);
                return await FailAsync(request, "No items to reserve", cancellationToken);
            }

            if (itemsList.Any(i => i.Quantity <= 0))
            {
                logger.LogWarning("Stock reservation for {CorrelationId} has a quantity of zero or less", request.CorrelationId);
                return await FailAsync(request, "Every item quantity must be greater than zero", cancellationToken);
            }

            // Summed per product: two cart lines for one product (possible when two adds race) are
            // one reservation of both quantities, not a duplicate key that throws and leaves the saga
            // waiting for ever.
            var itemsDict = itemsList
                .GroupBy(i => i.ProductId)
                .ToDictionary(g => g.Key, g => g.Sum(i => i.Quantity));
            var productIds = itemsDict.Keys.ToList();

            logger.LogInformation("Reserving stock for {Count} products", productIds.Count);

            for (var attempt = 1; ; attempt++)
            {
                // Start every attempt from committed values. A tracked product would be returned
                // as-is by the query below, already decremented, if a previous run left it. Our
                // conflict retry needs this. A re-run of the whole handler is already covered by
                // TxBehavior (rollback, and a cleared change tracker on each execution-strategy
                // attempt); this detach is extra defence there. Only Product entries are detached,
                // so nothing else pending is dropped.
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

                // The stock change is saved on its own, before StockReservedEvent is enqueued, so that
                // event is built exactly once, for the attempt that succeeded. The sync events (one
                // SyncEvent<ProductData> per product) are written by the sync interceptor in this
                // stock save; on a conflict they are discarded below with the stale products, so
                // neither the retry nor the give-up path commits them. Both saves rely on
                // TxBehavior's transaction to commit together.
                //
                // The explicit savepoint matters when several products are reserved: one UPDATE can
                // match while another finds its xmin moved. Rolling back to it undoes the matched
                // decrements and releases their row locks, so the retry re-reads committed stock
                // instead of our own uncommitted decrement (which would be taken twice). EF opens an
                // automatic savepoint of its own for the same purpose; this one does not depend on
                // AutoSavepointsEnabled. Without a transaction (EF InMemory in unit tests) there is
                // nothing to roll back: SaveChanges is atomic on its own.
                var savepointTx = dbContext.Database.CurrentTransaction is { SupportsSavepoints: true } tx ? tx : null;
                if (savepointTx is not null)
                {
                    // Each conflicting attempt nests another savepoint with the same name. That is
                    // harmless: Postgres uses the newest one, and commit drops them all.
                    await savepointTx.CreateSavepointAsync(StockSavepoint, cancellationToken);
                }

                try
                {
                    await dbContext.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateConcurrencyException ex)
                {
                    // Another checkout, a release or an admin edit wrote one of these products after
                    // we read it, so our stock figures are stale. Undo whatever this attempt wrote.
                    if (savepointTx is not null)
                    {
                        await savepointTx.RollbackToSavepointAsync(StockSavepoint, cancellationToken);
                    }

                    // Detach the stale, already-decremented instances now as well, with the sync
                    // events written for them: the retry and the give-up path below save this same
                    // context, which would otherwise replay the stale write and publish its stock.
                    // Not every failed save raises an EF failure hook (an exception from a later
                    // interceptor raises none), so the sync interceptor cannot always discard them.
                    DetachTrackedProducts();
                    dbContext.DiscardPendingSyncEvents();

                    if (attempt == MaxAttempts)
                    {
                        logger.LogWarning(ex, "Stock reservation for {CorrelationId} still conflicted after {Attempts} attempts",
                            request.CorrelationId, attempt);
                        return await FailAsync(request, "Stock changed concurrently; reservation could not be applied", cancellationToken);
                    }

                    logger.LogInformation("Stock reservation for {CorrelationId} conflicted on attempt {Attempt}; retrying on fresh stock",
                        request.CorrelationId, attempt);

                    // Every loser of a conflict retries at once and would collide again; jitter
                    // spreads them out. No row locks are held while waiting (the savepoint
                    // rollback released any this attempt took).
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
