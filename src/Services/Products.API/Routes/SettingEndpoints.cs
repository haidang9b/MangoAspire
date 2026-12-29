using Mango.Infrastructure.Extensions;
using Products.API.Features.Settings;

namespace Products.API.Routes;

public static class SettingEndpoints
{
    extension(WebApplication routeGroupBuilder)
    {
        public RouteGroupBuilder MapSettingsApi()
        {
            // Store settings are admin-only: reading and changing them both need an admin token.
            var group = routeGroupBuilder.MapGroup("/api/settings")
                .WithTags("Settings")
                .RequireAuthorization(AuthorizationOptionsExtensions.AdminPolicy);

            group.MapGet("/", async (ISender sender, CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(new GetSettings.Query(), cancellationToken);
                return result.ToHttpResult();
            });

            group.MapPut("/", async (UpdateSetting.Command command, ISender sender, CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(command, cancellationToken);
                return result.ToHttpResult();
            });

            return group;
        }
    }
}
