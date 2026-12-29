using Mango.Core.Auth;
using Mango.Infrastructure.Extensions;
using Microsoft.AspNetCore.Mvc;
using Orders.API.Features.Orders;

namespace Orders.API.Routes;

public static class OrderEndpoints
{
    extension(WebApplication routeGroupBuilder)
    {
        public RouteGroupBuilder MapOrdersApi()
        {
            // ApiScope on the group, so a route added later is protected too. The default policy
            // used before accepted any signed-in token, with or without the mango scope.
            var group = routeGroupBuilder.MapGroup("/api/orders")
                .WithTags("Orders")
                .RequireAuthorization(AuthPolicies.ApiScope);

            group.MapGet("/", async (
                int pageIndex,
                int pageSize,
                [FromServices] ISender sender,
                [FromServices] ICurrentUserContext userContext,
                CancellationToken cancellationToken
            ) =>
            {
                var result = await sender.SendAsync(new GetUserOrders.Query
                {
                    UserId = userContext.UserId ?? string.Empty,
                    PageIndex = pageIndex,
                    PageSize = pageSize
                }, cancellationToken);
                return result.ToHttpResult();
            })
            .WithName("GetUserOrders");


            group.MapGet("/{id:guid}", async (
                Guid id,
                [FromServices] ISender sender,
                [FromServices] ICurrentUserContext userContext,
                CancellationToken cancellationToken
            ) =>
            {
                var result = await sender.SendAsync(new GetOrderById.Query
                {
                    OrderId = id,
                    UserId = userContext.UserId ?? string.Empty
                }, cancellationToken);
                return result.ToHttpResult();
            })
            .WithName("GetOrderById");

            return group;
        }
    }
}
