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
                // An inactive coupon answers like an unknown one: ShoppingCart's ApplyCoupon and
                // checkout both read a null payload as "not valid", so deactivating takes effect
                // for carts that already hold the code.
                var coupon = await dbContext.Coupons
                    .AsNoTracking()
                    .Where(x => x.Code == request.Code && x.IsActive)
                    .Select(coupon => new CouponDto
                    {
                        Id = coupon.Id,
                        Code = coupon.Code,
                        DiscountAmount = coupon.DiscountAmount,
                        IsActive = coupon.IsActive
                    })
                    .FirstOrDefaultAsync(cancellationToken);

                return ResultModel<CouponDto>.Create(coupon);
            }
        }
    }
}
