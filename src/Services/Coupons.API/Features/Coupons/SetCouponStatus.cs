using Mango.Core.Exceptions;

namespace Coupons.API.Features.Coupons;

/// <summary>
/// Activates or deactivates a coupon, and changes nothing else. Kept apart from
/// <see cref="UpdateCoupon"/> so neither operation writes back a value the admin's page may have
/// loaded before another admin changed it.
/// </summary>
public class SetCouponStatus
{
    public record Command : ICommand<bool>
    {
        /// <summary>Taken from the route, not the body.</summary>
        public Guid Id { get; init; }

        public bool IsActive { get; init; }

        public class Validator : AbstractValidator<Command>
        {
            public Validator()
            {
                RuleFor(x => x.Id).NotEmpty();
            }
        }

        internal class Handler(CouponDbContext dbContext) : IRequestHandler<Command, ResultModel<bool>>
        {
            public async Task<ResultModel<bool>> HandleAsync(Command request, CancellationToken cancellationToken)
            {
                var coupon = await dbContext.Coupons.FindAsync([request.Id], cancellationToken)
                    ?? throw new DataVerificationException("Coupon not found");

                coupon.IsActive = request.IsActive;

                await dbContext.SaveChangesAsync(cancellationToken);

                return ResultModel<bool>.Create(true);
            }
        }
    }
}
