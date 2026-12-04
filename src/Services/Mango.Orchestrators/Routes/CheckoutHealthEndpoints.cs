using Mango.Orchestrators.Extensions;
using Mango.Orchestrators.Features.CheckoutHealth;
using Mediator.Abstractions;
using Microsoft.AspNetCore.Mvc;

namespace Mango.Orchestrators.Routes;

public static class CheckoutHealthEndpoints
{
    extension(WebApplication app)
    {
        public RouteGroupBuilder MapCheckoutHealthApi()
        {
            var group = app.MapGroup("/api/checkout-health")
                .WithTags("Checkout Health")
                .RequireAuthorization(AuthorizationOptionsExtensions.AdminPolicy);

            group.MapGet("/", async ([FromServices] ISender sender) =>
            {
                var result = await sender.SendAsync(new GetCheckoutHealth.Query());
                return Results.Ok(result);
            })
            .WithName("GetCheckoutHealth");

            return group;
        }
    }
}
