using Coupons.API.Features.Coupons;
using Mango.Core.Auth;
using Mango.Infrastructure.Extensions;

namespace Coupons.API.Routes;

public static class CouponEndponts
{
    extension(WebApplication app)
    {
        public WebApplication MapCouponEndpoints()
        {
            // Every caller (ShoppingCart apply-coupon and checkout, the ChatAgent coupon plugin,
            // Mango.Web's cart, the SPA cart) runs inside a signed-in request and forwards the
            // user's token. Anonymous lookups would let anyone enumerate coupon codes.
            var routeGroupBuilder = app.MapGroup("/api/coupons")
                .WithTags("Coupons")
                .RequireAuthorization(AuthPolicies.ApiScope);

            // Signed-in callers only (ApiScope, from the group): ShoppingCart, the chat agent and both
            // frontends look coupons up by code. Inactive coupons answer with a null payload.
            routeGroupBuilder.MapGet("/{code}", async (string code, ISender sender, CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(new GetCoupon.Query
                {
                    Code = code
                }, cancellationToken);
                return result.ToHttpResult();
            });

            // Admin: enforced here, not only by the SPA's AdminRoute. Anyone who can create a
            // coupon can zero an order total.
            var adminGroup = routeGroupBuilder.MapGroup("/")
                .RequireAuthorization(AuthorizationOptionsExtensions.AdminPolicy);

            adminGroup.MapGet("/", async (ISender sender, CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(new GetCoupons.Query(), cancellationToken);
                return result.ToHttpResult();
            });

            adminGroup.MapPost("/", async (CreateCoupon.Command command, ISender sender, CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(command, cancellationToken);
                // Points at the lookup, which is by stored code, not by id.
                return result.ToHttpResult(() => Results.Created($"/api/coupons/{CreateCoupon.NormalizeCode(command.Code)}", result));
            });

            // Discount and status are separate writes, so neither sends back a stale copy of the other.
            adminGroup.MapPut("/{id:guid}", async (Guid id, UpdateCoupon.Command command, ISender sender, CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(command with { Id = id }, cancellationToken);
                return result.ToHttpResult();
            });

            adminGroup.MapPut("/{id:guid}/status", async (Guid id, SetCouponStatus.Command command, ISender sender, CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(command with { Id = id }, cancellationToken);
                return result.ToHttpResult();
            });

            return app;
        }
    }
}
