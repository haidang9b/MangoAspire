using Products.API.Features.Settings;

namespace Products.API.Routes;

public static class SettingEndpoints
{
    extension(WebApplication routeGroupBuilder)
    {
        public RouteGroupBuilder MapSettingsApi()
        {
            // NOTE: unauthenticated, like every other endpoint in this service. The SPA shows
            // these settings to admins only; lock this group down when Products.API gets auth.
            var group = routeGroupBuilder.MapGroup("/api/settings")
                .WithTags("Settings");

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
