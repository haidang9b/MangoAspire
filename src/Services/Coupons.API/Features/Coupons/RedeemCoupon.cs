using System.Globalization;
using Coupons.API.Dtos;
using Mango.Core.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace Coupons.API.Features.Coupons;

/// <summary>
/// Counts one checkout's use of a coupon, after checking every rule: active, not expired, the
/// cart's subtotal at least the minimum order and greater than the discount, and uses left in total
/// and for this shopper. ShoppingCart's checkout calls it (forwarding the shopper's token) before it
/// publishes the checkout, so a refusal stops the checkout and nothing reaches the saga.
/// </summary>
/// <remarks>
/// The use is given back by <see cref="ReleaseCouponRedemption"/> when the checkout's order is
/// cancelled. There is deliberately no endpoint that gives a use back on request: a shopper could
/// call it after a completed order and use the coupon again.
/// </remarks>
public class RedeemCoupon
{
    internal const string NotAvailableMessage = "That coupon is no longer available, please review your order.";
    internal const string ExpiredMessage = "That coupon has expired, please review your order.";
    internal const string CoversWholeOrderMessage = "That coupon's discount covers the whole order; add more items or remove the coupon.";
    internal const string FullyRedeemedMessage = "That coupon has been fully redeemed.";
    internal const string AlreadyUsedMessage = "You have already used that coupon the maximum number of times.";
    internal const string OtherShoppersCartMessage = "That coupon cannot be used for this cart.";

    public record Command : ICommand<CouponRedemptionDto>
    {
        /// <summary>The code as the cart holds it: the stored code, which the lookup returned.</summary>
        public required string Code { get; init; }

        /// <summary>The checking-out cart. One use per cart, so a retry of the same cart counts once.</summary>
        public Guid CartId { get; init; }

        /// <summary>The cart's subtotal as ShoppingCart computed it from the catalogue.</summary>
        public decimal Subtotal { get; init; }

        /// <summary>Taken from the caller's token by the route, never from the body.</summary>
        public string UserId { get; init; } = string.Empty;

        public class Validator : AbstractValidator<Command>
        {
            public Validator()
            {
                RuleFor(x => x.Code).NotEmpty().MaximumLength(50);
                RuleFor(x => x.CartId).NotEmpty();
                RuleFor(x => x.Subtotal).GreaterThan(0);
                RuleFor(x => x.UserId).NotEmpty();
            }
        }

        internal class Handler(CouponDbContext dbContext) : IRequestHandler<Command, ResultModel<CouponRedemptionDto>>
        {
            public async Task<ResultModel<CouponRedemptionDto>> HandleAsync(Command request, CancellationToken cancellationToken)
            {
                var now = DateTime.UtcNow;

                await LockCouponAsync(request.Code, cancellationToken);

                var coupon = await dbContext.Coupons
                    .FirstOrDefaultAsync(x => x.Code == request.Code, cancellationToken)
                    ?? throw new DataVerificationException(NotAvailableMessage);

                var redemption = await dbContext.CouponRedemptions
                    .FirstOrDefaultAsync(r => r.CouponId == coupon.Id && r.CartId == request.CartId, cancellationToken);

                if (redemption is not null && redemption.UserId != request.UserId)
                {
                    throw new DataVerificationException(OtherShoppersCartMessage);
                }

                // Already counted for this cart: an HTTP retry, a double submit, or a retry after the
                // cart's own save failed. Such a use was valid when counted, so it is honoured even if
                // the coupon was deactivated or expired since (refusing would leave it counted with
                // nothing to give it back), and the limits it already fills are not checked again.
                var alreadyCounted = redemption is { ReleasedAt: null };

                if (!alreadyCounted)
                {
                    // Unknown and inactive answer alike, as the public lookup does.
                    if (!coupon.IsActive)
                    {
                        throw new DataVerificationException(NotAvailableMessage);
                    }

                    if (coupon.ExpiresAt <= now)
                    {
                        throw new DataVerificationException(ExpiredMessage);
                    }
                }

                // The cart may have changed since a use was counted for it, so the subtotal rules
                // always apply.
                if (coupon.MinOrderAmount is { } minimum && request.Subtotal < minimum)
                {
                    throw new DataVerificationException(string.Create(CultureInfo.InvariantCulture,
                        $"That coupon needs an order of at least {minimum:0.00}."));
                }

                // A total of zero cannot be paid (Payments declines it), so a discount must leave
                // something to pay, whatever the minimum says.
                if (coupon.DiscountAmount >= request.Subtotal)
                {
                    throw new DataVerificationException(CoversWholeOrderMessage);
                }

                if (alreadyCounted)
                {
                    return Redeemed(coupon);
                }

                if (coupon.MaxUses is { } maxUses
                    && await CountUsesAsync(coupon.Id, userId: null, cancellationToken) >= maxUses)
                {
                    throw new DataVerificationException(FullyRedeemedMessage);
                }

                if (coupon.MaxUsesPerUser is { } maxUsesPerUser
                    && await CountUsesAsync(coupon.Id, request.UserId, cancellationToken) >= maxUsesPerUser)
                {
                    throw new DataVerificationException(AlreadyUsedMessage);
                }

                if (redemption is null)
                {
                    dbContext.CouponRedemptions.Add(new CouponRedemption
                    {
                        Id = Guid.NewGuid(),
                        CouponId = coupon.Id,
                        UserId = request.UserId,
                        CartId = request.CartId,
                        RedeemedAt = now
                    });
                }
                else
                {
                    // Given back after an earlier checkout of this cart failed: count it again.
                    redemption.ReleasedAt = null;
                    redemption.RedeemedAt = now;
                }

                await dbContext.SaveChangesAsync(cancellationToken);

                return Redeemed(coupon);
            }

            /// <summary>
            /// Locks the coupon's row until the command's transaction ends, so two checkouts racing
            /// for the last use (or a shopper's last use) are checked one after the other. An admin
            /// edit of the same coupon waits for it too.
            /// </summary>
            private async Task LockCouponAsync(string code, CancellationToken cancellationToken)
            {
                // EF InMemory (unit tests) has neither SQL nor locks.
                if (!dbContext.Database.IsRelational())
                {
                    return;
                }

                // Without TxBehavior's transaction the lock would end with the statement.
                if (dbContext.Database.CurrentTransaction is null)
                {
                    throw new InvalidOperationException(
                        "Coupon redemptions must run inside the command's transaction: register TxBehavior.");
                }

                await dbContext.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM coupons WHERE code = {code} FOR UPDATE", cancellationToken);
            }

            /// <summary>Uses that still count: given-back ones are left out.</summary>
            private Task<int> CountUsesAsync(Guid couponId, string? userId, CancellationToken cancellationToken)
                => dbContext.CouponRedemptions
                    .CountAsync(r => r.CouponId == couponId
                        && r.ReleasedAt == null
                        && (userId == null || r.UserId == userId), cancellationToken);

            private static ResultModel<CouponRedemptionDto> Redeemed(Coupon coupon)
                => ResultModel<CouponRedemptionDto>.Create(new CouponRedemptionDto
                {
                    Code = coupon.Code,
                    DiscountAmount = coupon.DiscountAmount
                });
        }
    }
}
