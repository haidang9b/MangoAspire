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
            // No rule on Items: a validation failure dead-letters the command, and an empty release
            // has nothing to undo, so the handler simply releases nothing (BUG-COUPON-001).
            RuleFor(x => x.CorrelationId).NotEmpty();
        }
    }

    internal class Handler(
        ProductDbContext dbContext,
        ILogger<Handler> logger
    ) : IRequestHandler<Command, ResultModel<bool>>
    {
        public async Task<ResultModel<bool>> HandleAsync(Command request, CancellationToken cancellationToken)
        {
            var itemsDict = SumByProduct(request.Items ?? []);

            logger.LogInformation("Releasing stock for {Count} products", itemsDict.Count);

            var missingProducts = new List<Guid>();

            // A release only adds stock, so it is one atomic UPDATE per product
            // (available_stock = available_stock + n) rather than a read-modify-write: concurrent
            // releases and reservations queue on the row lock and none can be lost or conflict.
            // It runs at once inside TxBehavior's transaction and still changes xmin, so a stale
            // reservation or admin edit of the same product still detects the change. Products are
            // updated in id order so two multi-product releases lock rows in the same order.
            foreach (var (productId, quantity) in itemsDict.OrderBy(i => i.Key))
            {
                var updated = await dbContext.Products
                    .Where(p => p.Id == productId)
                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.AvailableStock, p => p.AvailableStock + quantity), cancellationToken);

                if (updated == 0)
                {
                    missingProducts.Add(productId);
                    continue;
                }

                logger.LogInformation("Released {Quantity} of product {ProductId}", quantity, productId);
            }

            // Log missing products (non-blocking)
            if (missingProducts.Count > 0)
            {
                logger.LogWarning("Products not found for release: {ProductIds}", string.Join(", ", missingProducts));
            }

            return ResultModel<bool>.Create(true);
        }

        /// <summary>
        /// The quantity to give back per product. A product listed twice (two cart lines for it,
        /// which a reservation now accepts and sums) is released once for both, instead of a
        /// duplicate key that throws, dead-letters the release and strands the reserved stock.
        /// </summary>
        internal static Dictionary<Guid, int> SumByProduct(IEnumerable<Command.StockItem> items)
            => items
                .GroupBy(i => i.ProductId)
                .ToDictionary(g => g.Key, g => g.Sum(i => i.Quantity));
    }
}
