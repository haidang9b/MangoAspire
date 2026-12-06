namespace OpenIdentity.App.Routes;

public static class ResourceEndpoints
{
    public static RouteGroupBuilder MapResourcesApi(this RouteGroupBuilder group)
    {
        var resourcesApi = group.MapGroup("/resources");

        resourcesApi.MapGet("/", async (IOpenIddictScopeManager manager, CancellationToken cancellationToken) =>
        {
            var scopes = new List<object>();
            await foreach (var scope in manager.ListAsync(cancellationToken: cancellationToken))
            {
                scopes.Add(scope);
            }
            return Results.Ok(scopes);
        });

        resourcesApi.MapPost("/", async (IOpenIddictScopeManager manager, [FromBody] OpenIddictScopeDescriptor descriptor, CancellationToken cancellationToken) =>
        {
            var scope = await manager.CreateAsync(descriptor, cancellationToken);
            return Results.Ok(scope);
        });

        resourcesApi.MapDelete("/{name}", async (IOpenIddictScopeManager manager, string name, CancellationToken cancellationToken) =>
        {
            var scope = await manager.FindByNameAsync(name, cancellationToken);
            if (scope != null)
            {
                await manager.DeleteAsync(scope, cancellationToken);
                return Results.Ok();
            }
            return Results.NotFound();
        });

        return resourcesApi;
    }
}

