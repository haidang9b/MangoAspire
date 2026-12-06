namespace OpenIdentity.App.Routes;

public static class ClientEndpoints
{

    public static RouteGroupBuilder MapClientsApi(this RouteGroupBuilder group)
    {
        var clientsApi = group.MapGroup("/clients");

        clientsApi.MapGet("/", async (IOpenIddictApplicationManager manager, CancellationToken cancellationToken) =>
        {
            var clients = new List<object>();
            await foreach (var client in manager.ListAsync(cancellationToken: cancellationToken))
            {
                clients.Add(new
                {
                    ClientId = await manager.GetClientIdAsync(client, cancellationToken),
                    DisplayName = await manager.GetDisplayNameAsync(client, cancellationToken),
                    Type = await manager.GetClientTypeAsync(client, cancellationToken)
                });
            }
            return Results.Ok(clients);
        });

        clientsApi.MapPost("/", async (IOpenIddictApplicationManager manager, [FromBody] OpenIddictApplicationDescriptor descriptor, CancellationToken cancellationToken) =>
        {
            var client = await manager.CreateAsync(descriptor, cancellationToken);
            return Results.Ok(client);
        });

        clientsApi.MapDelete("/{clientId}", async (IOpenIddictApplicationManager manager, string clientId, CancellationToken cancellationToken) =>
        {
            var client = await manager.FindByClientIdAsync(clientId, cancellationToken);
            if (client != null)
            {
                await manager.DeleteAsync(client, cancellationToken);
                return Results.Ok();
            }
            return Results.NotFound();
        });

        return clientsApi;
    }
}

