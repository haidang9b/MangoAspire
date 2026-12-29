using Mango.Infrastructure.Extensions;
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

            group.MapGet("/", async ([FromServices] ISender sender, CancellationToken cancellationToken) =>
            {
                // A closed admin tab cancels the aggregate query.
                var result = await sender.SendAsync(new GetCheckoutHealth.Query(), cancellationToken);
                return result.ToHttpResult();
            })
            .WithName("GetCheckoutHealth");

            return group;
        }
    }
}
