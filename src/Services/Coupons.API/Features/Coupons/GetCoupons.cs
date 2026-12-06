using Coupons.API.Dtos;
using Microsoft.EntityFrameworkCore;

namespace Coupons.API.Features.Coupons;

/// <summary>Every coupon, active or not, for the admin list. Unpaged: there are only a handful.</summary>
public class GetCoupons
{
    public record Query : IQuery<List<CouponDto>>
    {
        internal class Handler(CouponDbContext dbContext) : IRequestHandler<Query, ResultModel<List<CouponDto>>>
        {
            public async Task<ResultModel<List<CouponDto>>> HandleAsync(Query request, CancellationToken cancellationToken)
            {
                var coupons = await dbContext.Coupons
                    .AsNoTracking()
                    .OrderBy(x => x.Code)
                    .Select(coupon => new CouponDto
                    {
                        Id = coupon.Id,
                        Code = coupon.Code,
                        DiscountAmount = coupon.DiscountAmount,
                        IsActive = coupon.IsActive,
                        MinOrderAmount = coupon.MinOrderAmount,
                        ExpiresAt = coupon.ExpiresAt,
                        MaxUses = coupon.MaxUses,
                        MaxUsesPerUser = coupon.MaxUsesPerUser,
                        // Uses given back after a failed checkout no longer count.
                        UsedCount = coupon.Redemptions.Count(r => r.ReleasedAt == null)
                    })
                    .ToListAsync(cancellationToken);

                return ResultModel<List<CouponDto>>.Create(coupons);
            }
        }
    }
}
