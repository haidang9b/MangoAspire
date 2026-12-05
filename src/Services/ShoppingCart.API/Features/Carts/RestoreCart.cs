using Microsoft.EntityFrameworkCore;

namespace ShoppingCart.API.Features.Carts;

/// <summary>
/// Gives a customer back the cart that checkout deleted, after the checkout saga failed or timed out
/// (<c>CheckoutFailedEvent</c>). Without a cart the customer gets a new one; with one, the restored
/// lines are merged into it.
/// </summary>
public class RestoreCart
{
    public class Command : IIdentifiedCommand<bool>
    {
        /// <summary>The <c>CheckoutFailedEvent</c>'s id: deterministic per saga, so a redelivery restores once.</summary>
        public Guid Id { get; set; }

        public Guid CorrelationId { get; init; }

        public required string UserId { get; init; }

        public string? CouponCode { get; init; }

        public IReadOnlyList<Line> Lines { get; init; } = [];

        public bool CreateDefaultResponse() => false;

        public record Line(Guid ProductId, int Count);
    }

    public class Validator : AbstractValidator<Command>
    {
        public Validator()
        {
            RuleFor(x => x.Id).NotEmpty();
            RuleFor(x => x.UserId).NotEmpty();
            // Lines are not validated here: a bad line is skipped by the handler rather than failing,
            // and dead-lettering, the whole restore.
            RuleFor(x => x.Lines).NotNull();
        }
    }

    internal class Handler(
        ShoppingCartDbContext dbContext,
        ILogger<Handler> logger
    ) : IRequestHandler<Command, ResultModel<bool>>
    {
        public async Task<ResultModel<bool>> HandleAsync(Command request, CancellationToken cancellationToken)
        {
            var requested = request.Lines
                .Where(line => line.ProductId != Guid.Empty && line.Count > 0)
                .GroupBy(line => line.ProductId)
                .ToDictionary(group => group.Key, group => group.Sum(line => (long)line.Count));

            // Only products still in the replicated catalogue: a delisted one is tombstoned, and
            // UpsertCart refuses it too; an unknown one would break the foreign key.
            var productIds = requested.Keys.ToList();
            var available = await dbContext.Products
                .AsNoTracking()
                .Where(p => productIds.Contains(p.Id) && !p.IsDeleted)
                .Select(p => p.Id)
                .ToListAsync(cancellationToken);

            var lines = requested
                .Where(line => available.Contains(line.Key))
                .ToDictionary(line => line.Key, line => Cap(line.Value));

            if (lines.Count == 0)
            {
                logger.LogInformation("Checkout {CorrelationId}: nothing left to restore to the cart", request.CorrelationId);
                return ResultModel<bool>.Create(false);
            }

            var cartHeader = await dbContext.CartHeaders
                .Include(h => h.CartDetails)
                .FirstOrDefaultAsync(h => h.UserId == request.UserId, cancellationToken);

            if (cartHeader is null)
            {
                // A new row: the checked-out cart was deleted, and its id stays with the failed saga.
                cartHeader = new CartHeader
                {
                    Id = Guid.NewGuid(),
                    UserId = request.UserId,
                    CouponCode = request.CouponCode ?? string.Empty
                };
                await dbContext.CartHeaders.AddAsync(cartHeader, cancellationToken);
            }
            else if (string.IsNullOrEmpty(cartHeader.CouponCode))
            {
                // A cart holds one coupon: the customer's current one wins. Checkout re-verifies it.
                cartHeader.CouponCode = request.CouponCode ?? string.Empty;
            }

            foreach (var (productId, count) in lines)
            {
                var existing = cartHeader.CartDetails.FirstOrDefault(d => d.ProductId == productId);
                if (existing is null)
                {
                    cartHeader.CartDetails.Add(new CartDetails
                    {
                        CartHeaderId = cartHeader.Id,
                        ProductId = productId,
                        Count = count
                    });
                }
                else
                {
                    existing.Count = Cap((long)existing.Count + count);
                }
            }

            await dbContext.SaveChangesAsync(cancellationToken);

            logger.LogInformation("Checkout {CorrelationId}: restored {LineCount} line(s) to the cart of user {UserId}",
                request.CorrelationId, lines.Count, request.UserId);

            return ResultModel<bool>.Create(true);
        }

        /// <summary>The same per-line ceiling the cart enforces when items are added.</summary>
        private static int Cap(long count) => (int)Math.Min(count, UpsertCart.MaxLineQuantity);
    }
}
