using Microsoft.EntityFrameworkCore;

namespace Coupons.API.Features.Coupons;

/// <summary>
/// Gives a checkout's coupon use back after its order was cancelled (the saga failed at stock or
/// payment), so a failed checkout costs the shopper nothing. Run once per
/// <c>OrderCancelledEvent</c>: <c>IdentifiedBehavior</c> skips a redelivered one.
/// </summary>
public class ReleaseCouponRedemption
{
    public record Command : IIdentifiedCommand<bool>
    {
        /// <summary>The <c>OrderCancelledEvent</c>'s id, the processed-message key.</summary>
        public Guid Id { get; set; }

        public required string CouponCode { get; init; }

        public Guid CartId { get; init; }

        public bool CreateDefaultResponse() => false;

        public class Validator : AbstractValidator<Command>
        {
            public Validator()
            {
                RuleFor(x => x.CouponCode).NotEmpty();
                RuleFor(x => x.CartId).NotEmpty();
            }
        }

        internal class Handler(
            CouponDbContext dbContext,
            ILogger<Handler> logger
        ) : IRequestHandler<Command, ResultModel<bool>>
        {
            public async Task<ResultModel<bool>> HandleAsync(Command request, CancellationToken cancellationToken)
            {
                var redemption = await dbContext.CouponRedemptions
                    .FirstOrDefaultAsync(r => r.CartId == request.CartId
                        && r.Coupon!.Code == request.CouponCode
                        && r.ReleasedAt == null, cancellationToken);

                if (redemption is null)
                {
                    // Nothing counted for this cart: a checkout from before use tracking, or already given back.
                    logger.LogInformation("No counted use of coupon {CouponCode} for cart {CartId} to give back",
                        request.CouponCode, request.CartId);
                    return ResultModel<bool>.Create(false);
                }

                redemption.ReleasedAt = DateTime.UtcNow;
                await dbContext.SaveChangesAsync(cancellationToken);

                logger.LogInformation("Gave back the use of coupon {CouponCode} for cart {CartId}",
                    request.CouponCode, request.CartId);
                return ResultModel<bool>.Create(true);
            }
        }
    }
}
