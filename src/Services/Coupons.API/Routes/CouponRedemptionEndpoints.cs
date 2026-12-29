using System.Security.Claims;
using Coupons.API.Features.Coupons;
using Mango.Infrastructure.Extensions;

namespace Coupons.API.Routes;

public static class CouponRedemptionEndpoints
{
    public const string RedemptionsPath = "/api/coupon-redemptions";

    extension(WebApplication app)
    {
        public WebApplication MapCouponRedemptionEndpoints()
        {
            // Internal: ShoppingCart's checkout counts a coupon use here, forwarding the shopper's
            // token. It sits outside /api/coupons on purpose: the gateway routes only
            // /api/coupons/{**catch-all}, so a browser cannot reach this through the gateway. The
            // shopper is taken from the token, never from the body.
            app.MapPost(RedemptionsPath, async (RedeemCoupon.Command command, ClaimsPrincipal user, ISender sender, CancellationToken cancellationToken) =>
            {
                var userId = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub");
                var result = await sender.SendAsync(command with { UserId = userId ?? string.Empty }, cancellationToken);
                return result.ToHttpResult();
            })
            .WithTags("Coupons")
            .RequireAuthorization();

            return app;
        }
    }
}
