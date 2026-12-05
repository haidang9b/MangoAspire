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

            group.MapGet("/", async (ISender sender) =>
            {
                var result = await sender.SendAsync(new GetSettings.Query());
                return Results.Ok(result);
            });

            group.MapPut("/", async (UpdateSetting.Command command, ISender sender) =>
            {
                var result = await sender.SendAsync(command);
                return Results.Ok(result);
            });

            return group;
        }
    }
}
