using Microsoft.EntityFrameworkCore;
using OpenIdentity.App.Services;

namespace OpenIdentity.App.Routes;

public static class RoleEndpoints
{
    public static RouteGroupBuilder MapRolesApi(this RouteGroupBuilder group)
    {
        var rolesApi = group.MapGroup("/roles");

        rolesApi.MapGet("/", async (RoleManager<IdentityRole> manager, CancellationToken cancellationToken) =>
            Results.Ok(await manager.Roles.ToListAsync(cancellationToken)));

        rolesApi.MapPost("/", async (RoleManager<IdentityRole> manager, string name) =>
        {
            if (string.IsNullOrWhiteSpace(name)) return Results.BadRequest();
            var result = await manager.CreateAsync(new IdentityRole(name));
            return result.Succeeded ? Results.Ok() : Results.BadRequest(result.Errors);
        });

        rolesApi.MapDelete("/{name}", async (RoleManager<IdentityRole> manager, UserProfileCache userProfileCache, string name) =>
        {
            var role = await manager.FindByNameAsync(name);
            if (role != null)
            {
                await manager.DeleteAsync(role);

                // Any cached profile may still list the deleted role. Not cancellable: the role is
                // already gone, and a client disconnect must not leave profiles listing it.
                await userProfileCache.InvalidateAllAsync(CancellationToken.None);

                return Results.Ok();
            }
            return Results.NotFound();
        });

        return rolesApi;
    }
}

