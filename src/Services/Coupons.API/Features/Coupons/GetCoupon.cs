using Coupons.API.Dtos;
using Microsoft.EntityFrameworkCore;

namespace Coupons.API.Features.Coupons;

public class GetCoupon
{
    public record Query : IQuery<CouponDto>
    {
        public required string Code { get; init; }

        public class Validator : AbstractValidator<Query>
        {
            public Validator()
            {
                RuleFor(x => x.Code).NotEmpty();
            }
        }

        internal class Handler(CouponDbContext dbContext) : IRequestHandler<Query, ResultModel<CouponDto>>
        {
            public async Task<ResultModel<CouponDto>> HandleAsync(Query request, CancellationToken cancellationToken)
            {
                var now = DateTime.UtcNow;

                // An inactive or expired coupon answers like an unknown one: ShoppingCart's
                // ApplyCoupon reads a null payload as "not valid", so deactivating or expiring takes
                // effect at once. Checkout re-checks every rule when it counts the use.
                var coupon = await dbContext.Coupons
                    .AsNoTracking()
                    .Where(x => x.Code == request.Code && x.IsActive && (x.ExpiresAt == null || x.ExpiresAt > now))
                    .Select(coupon => new CouponDto
                    {
                        Id = coupon.Id,
                        Code = coupon.Code,
                        DiscountAmount = coupon.DiscountAmount,
                        IsActive = coupon.IsActive,
                        MinOrderAmount = coupon.MinOrderAmount,
                        ExpiresAt = coupon.ExpiresAt
                    })
                    .FirstOrDefaultAsync(cancellationToken);

                return ResultModel<CouponDto>.Create(coupon);
            }
        }
    }
}
