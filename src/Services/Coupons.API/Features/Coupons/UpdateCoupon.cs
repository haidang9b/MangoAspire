using Mango.Core.Exceptions;

namespace Coupons.API.Features.Coupons;

/// <summary>
/// Changes a coupon's terms: its discount and its limits (minimum order, expiry, total and
/// per-shopper uses), all replaced together; an omitted limit is cleared. The code is deliberately
/// not editable: carts hold the code, so a renamed coupon would fail at checkout for every cart that
/// applied it. The active flag belongs to <see cref="SetCouponStatus"/>, so editing the terms from a
/// stale page cannot switch back on a coupon another admin has just deactivated.
/// </summary>
public class UpdateCoupon
{
    public record Command : ICommand<bool>
    {
        /// <summary>Taken from the route, not the body.</summary>
        public Guid Id { get; init; }

        public decimal DiscountAmount { get; init; }

        /// <summary>The smallest cart subtotal the coupon applies to; omitted means no minimum.</summary>
        public decimal? MinOrderAmount { get; init; }

        /// <summary>When the coupon stops working; omitted means never. Stored in UTC.</summary>
        public DateTimeOffset? ExpiresAt { get; init; }

        /// <summary>How many checkouts may use the coupon in total; omitted means no limit.</summary>
        public int? MaxUses { get; init; }

        /// <summary>How many checkouts one shopper may use it in; omitted means no limit.</summary>
        public int? MaxUsesPerUser { get; init; }

        public class Validator : AbstractValidator<Command>
        {
            public Validator()
            {
                RuleFor(x => x.Id).NotEmpty();
                // Whole cents only, as in CreateCoupon.
                RuleFor(x => x.DiscountAmount)
                    .GreaterThan(0)
                    .PrecisionScale(18, 2, ignoreTrailingZeros: true)
                    .WithMessage("Discount amount may have at most 2 decimal places.");

                // The limits follow CreateCoupon's rules: a minimum above the discount, in whole
                // cents; use limits of at least 1; per shopper no more than in total.
                RuleFor(x => x.MinOrderAmount)
                    .GreaterThan(x => x.DiscountAmount)
                    .WithMessage("Minimum order amount must be greater than the discount amount.")
                    .PrecisionScale(18, 2, ignoreTrailingZeros: true)
                    .WithMessage("Minimum order amount may have at most 2 decimal places.")
                    .When(x => x.MinOrderAmount is not null);

                RuleFor(x => x.MaxUses)
                    .GreaterThanOrEqualTo(1)
                    .When(x => x.MaxUses is not null);

                RuleFor(x => x.MaxUsesPerUser)
                    .GreaterThanOrEqualTo(1)
                    .When(x => x.MaxUsesPerUser is not null);

                RuleFor(x => x.MaxUsesPerUser)
                    .LessThanOrEqualTo(x => x.MaxUses!.Value)
                    .WithMessage("Maximum uses per customer cannot exceed the maximum uses.")
                    .When(x => x.MaxUsesPerUser is not null && x.MaxUses is not null);
            }
        }

        internal class Handler(CouponDbContext dbContext) : IRequestHandler<Command, ResultModel<bool>>
        {
            public async Task<ResultModel<bool>> HandleAsync(Command request, CancellationToken cancellationToken)
            {
                var coupon = await dbContext.Coupons.FindAsync([request.Id], cancellationToken)
                    ?? throw new DataVerificationException("Coupon not found");

                coupon.DiscountAmount = request.DiscountAmount;
                coupon.MinOrderAmount = request.MinOrderAmount;
                coupon.ExpiresAt = request.ExpiresAt?.UtcDateTime;
                coupon.MaxUses = request.MaxUses;
                coupon.MaxUsesPerUser = request.MaxUsesPerUser;

                await dbContext.SaveChangesAsync(cancellationToken);

                return ResultModel<bool>.Create(true);
            }
        }
    }
}
