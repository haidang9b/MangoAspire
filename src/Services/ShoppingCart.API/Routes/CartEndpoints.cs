using Mango.Core.Auth;
using Mango.Infrastructure.Extensions;
using Mango.RestApis.Requests;
using Microsoft.AspNetCore.Mvc;
using ShoppingCart.API.Features.Carts;
using ShoppingCart.API.Features.Carts.Checkout;
using ShoppingCart.API.Features.Carts.GetCarts;

namespace ShoppingCart.API.Routes;

public static class CartEndpoints
{
    extension(WebApplication routeGroupBuilder)
    {
        public RouteGroupBuilder MapCartApi()
        {
            // Applied to the group rather than per endpoint so a route added later cannot
            // silently ship unauthenticated. The whole cart API was previously reachable
            // anonymously, which made every ownership check below unenforceable.
            var group = routeGroupBuilder.MapGroup("/api/carts")
                .WithTags("Carts")
                .RequireAuthorization("ApiScope");

            group.MapGet("/{userId}", async (string userId, ISender sender, CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(new GetCardQuery(UserId: userId), cancellationToken);
                return result.ToHttpResult();
            });

            group.MapPost("/", async (AddToCartRequestDto addToCardDto, ISender sender, CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(new UpsertCart.Command
                {
                    Cart = addToCardDto
                }, cancellationToken);
                return result.ToHttpResult(bodyProperty: nameof(UpsertCart.Command.Cart));
            });

            group.MapPut("/", async (UpsertCart.Command command, ISender sender, CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(command, cancellationToken);
                return result.ToHttpResult();
            });

            group.MapDelete("/item/{cartDetailsId:guid}", async (Guid cartDetailsId, ISender sender, CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(new RemoveFromCart.Command { CartDetailsId = cartDetailsId }, cancellationToken);
                return result.ToHttpResult();
            });

            group.MapPost("/coupon", async (ApplyCoupon.Command command, ISender sender, CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(command, cancellationToken);
                return result.ToHttpResult();
            });

            group.MapDelete("/coupon", async (ISender sender, [FromServices] ICurrentUserContext userContext, CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(new RemoveCoupon.Command { UserId = userContext.UserId ?? string.Empty }, cancellationToken);
                return result.ToHttpResult();
            });

            // Not cancelled by a client disconnect: the checkout counts the coupon use in Coupons.API
            // before its own commit, so stopping in between would leave a use counted for a cart that
            // never checked out. Once started it runs to the end, as it always has.
            group.MapPost("/checkout", async (CheckoutRequestDto command, ISender sender) =>
            {
                var result = await sender.SendAsync(new CheckoutDto
                {
                    CheckoutRequestDto = command
                }, CancellationToken.None);
                return result.ToHttpResult(bodyProperty: nameof(CheckoutDto.CheckoutRequestDto));
            });

            return group;
        }
    }
}
