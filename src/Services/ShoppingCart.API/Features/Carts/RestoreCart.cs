using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ShoppingCart.API.Features.Carts;

/// <summary>
/// Gives a customer back the cart that checkout deleted, after the checkout saga failed or timed out
/// (<c>CheckoutFailedEvent</c>). Without a cart the customer gets a new one; with one, the restored
/// lines are merged into it. A checkout older than <see cref="MaxRestoreAge"/> is not restored.
/// </summary>
public class RestoreCart
{
    /// <summary>
    /// How old a checkout may be and still have its cart restored. A failure arrives within seconds,
    /// a timeout within about the saga timeout (plus any outage); after that the customer has likely
    /// rebuilt the cart or bought again, and old items coming back could be bought twice.
    /// </summary>
    public static readonly TimeSpan MaxRestoreAge = TimeSpan.FromHours(1);

    /// <summary>The unique index on <c>cart_headers.user_id</c>, as PostgreSQL names it in a violation.</summary>
    private const string CartHeaderUserIdIndex = "ix_cart_headers_user_id";

    /// <summary>Savepoint taken before inserting a user's first cart, inside <c>TxBehavior</c>'s transaction.</summary>
    private const string FirstCartSavepoint = "restore_cart_first_cart";

    public class Command : IIdentifiedCommand<bool>
    {
        /// <summary>The <c>CheckoutFailedEvent</c>'s id: deterministic per saga, so a redelivery restores once.</summary>
        public Guid Id { get; set; }

        public Guid CorrelationId { get; init; }

        public required string UserId { get; init; }

        public string? CouponCode { get; init; }

        /// <summary>When the customer checked out (UTC); null when unknown, which does not block a restore.</summary>
        public DateTime? CheckedOutAt { get; init; }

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
        TimeProvider timeProvider,
        ILogger<Handler> logger
    ) : IRequestHandler<Command, ResultModel<bool>>
    {
        public async Task<ResultModel<bool>> HandleAsync(Command request, CancellationToken cancellationToken)
        {
            if (request.CheckedOutAt is { } checkedOutAt
                && timeProvider.GetUtcNow().UtcDateTime - checkedOutAt > MaxRestoreAge)
            {
                // A long-stuck saga, or one swept long after the fact: the customer has moved on.
                logger.LogWarning("Checkout {CorrelationId} of user {UserId} from {CheckedOutAt:o} is older than {MaxRestoreAge}; its cart is not restored",
                    request.CorrelationId, request.UserId, checkedOutAt, MaxRestoreAge);
                return ResultModel<bool>.Create(false);
            }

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

            var cartHeader = await LoadCartAsync(request.UserId, cancellationToken);
            if (cartHeader is not null)
            {
                MergeInto(cartHeader, request.CouponCode, lines);
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            else
            {
                await CreateCartAsync(request, lines, cancellationToken);
            }

            logger.LogInformation("Checkout {CorrelationId}: restored {LineCount} line(s) to the cart of user {UserId}",
                request.CorrelationId, lines.Count, request.UserId);

            return ResultModel<bool>.Create(true);
        }

        /// <summary>
        /// Inserts a new cart (a new id: the checked-out cart's id stays with the failed saga). If the
        /// customer's first add-to-cart inserted one at the same moment, the unique index refuses this
        /// one; the lines are then merged into that cart instead of failing the restore for good.
        /// </summary>
        private async Task CreateCartAsync(Command request, IReadOnlyDictionary<Guid, int> lines, CancellationToken cancellationToken)
        {
            var cartHeader = new CartHeader
            {
                Id = Guid.NewGuid(),
                UserId = request.UserId,
                CouponCode = request.CouponCode ?? string.Empty
            };
            MergeInto(cartHeader, couponCode: null, lines);
            await dbContext.CartHeaders.AddAsync(cartHeader, cancellationToken);

            // PostgreSQL aborts the transaction on the unique violation handled below; rolling back to
            // this savepoint makes it usable again. Without a transaction (EF InMemory) there is
            // nothing to undo.
            var savepointTx = dbContext.Database.CurrentTransaction is { SupportsSavepoints: true } tx ? tx : null;
            if (savepointTx is not null)
            {
                await savepointTx.CreateSavepointAsync(FirstCartSavepoint, cancellationToken);
            }

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException
            {
                SqlState: PostgresErrorCodes.UniqueViolation,
                ConstraintName: CartHeaderUserIdIndex
            })
            {
                if (savepointTx is not null)
                {
                    await savepointTx.RollbackToSavepointAsync(FirstCartSavepoint, cancellationToken);
                }

                // Only the rejected header and its lines: a blanket ChangeTracker.Clear() would also drop
                // anything else pending on this context.
                foreach (var detail in cartHeader.CartDetails.ToList())
                {
                    dbContext.Entry(detail).State = EntityState.Detached;
                }

                dbContext.Entry(cartHeader).State = EntityState.Detached;

                var winner = await LoadCartAsync(request.UserId, cancellationToken)
                    ?? throw new InvalidOperationException($"User {request.UserId}'s cart was refused as a duplicate but cannot be found.");
                MergeInto(winner, request.CouponCode, lines);
                await dbContext.SaveChangesAsync(cancellationToken);
            }
        }

        private Task<CartHeader?> LoadCartAsync(string userId, CancellationToken cancellationToken)
            => dbContext.CartHeaders
                .Include(h => h.CartDetails)
                .FirstOrDefaultAsync(h => h.UserId == userId, cancellationToken);

        /// <summary>
        /// Adds the lines to the cart: a matching line's count grows (capped), other products are added.
        /// A cart holds one coupon: its own wins; <paramref name="couponCode"/> fills an empty one.
        /// </summary>
        private static void MergeInto(CartHeader cartHeader, string? couponCode, IReadOnlyDictionary<Guid, int> lines)
        {
            if (string.IsNullOrEmpty(cartHeader.CouponCode) && !string.IsNullOrEmpty(couponCode))
            {
                // Checkout re-verifies the coupon.
                cartHeader.CouponCode = couponCode;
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
        }

        private static int Cap(long count) => (int)Math.Min(count, CartDetails.MaxCount);
    }
}
