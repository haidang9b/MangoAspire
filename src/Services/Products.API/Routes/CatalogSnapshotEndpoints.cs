using Mango.Core.Auth;
using Mango.Infrastructure.Extensions;
using Products.API.Features.Catalog;

namespace Products.API.Routes;

/// <summary>
/// Operational endpoints for the catalog data sync.
/// </summary>
public static class CatalogSnapshotEndpoints
{
    extension(WebApplication routeGroupBuilder)
    {
        public RouteGroupBuilder MapCatalogSnapshotApi()
        {
            // Administrative: re-publishing every row is expensive and floods every consumer.
            // The path sits under /api/products, so the gateway's products route exposes it too.
            var group = routeGroupBuilder.MapGroup("/api/products/snapshots")
                .WithTags("Sync")
                .RequireAuthorization(AuthPolicies.AdminOnly);

            group.MapPost("/", async (ISender sender, CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(new PublishCatalogSnapshot.Command(), cancellationToken);
                return result.ToHttpResult();
            })
            .WithSummary("Publish a snapshot of the catalog")
            .WithDescription(
                "Re-publishes every product and catalog type as a sync event, so a consumer that is " +
                "empty or has lost events can rebuild its replica. Returns the number of events published.");

            return group;
        }
    }
}
