using Mango.Core.Exceptions;

namespace Coupons.API.Features.Coupons;

/// <summary>
/// Changes a coupon's discount, and nothing else. The code is deliberately not editable: carts hold
/// the code, so a renamed coupon would fail at checkout for every cart that applied it. The active
/// flag belongs to <see cref="SetCouponStatus"/>, so editing a discount from a stale page cannot
/// switch back on a coupon another admin has just deactivated.
/// </summary>
public class UpdateCoupon
{
    public record Command : ICommand<bool>
    {
        /// <summary>Taken from the route, not the body.</summary>
        public Guid Id { get; init; }

        public decimal DiscountAmount { get; init; }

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
            }
        }

        internal class Handler(CouponDbContext dbContext) : IRequestHandler<Command, ResultModel<bool>>
        {
            public async Task<ResultModel<bool>> HandleAsync(Command request, CancellationToken cancellationToken)
            {
                var coupon = await dbContext.Coupons.FindAsync([request.Id], cancellationToken)
                    ?? throw new DataVerificationException("Coupon not found");

                coupon.DiscountAmount = request.DiscountAmount;

                await dbContext.SaveChangesAsync(cancellationToken);

                return ResultModel<bool>.Create(true);
            }
        }
    }
}
