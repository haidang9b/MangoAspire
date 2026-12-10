using Duende.IdentityModel;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Services;
using Identity.API.Initializer;
using Identity.API.Models;
using Identity.API.Services;
using Mango.Core.Auth;
using Mango.Infrastructure.Extensions;

namespace Identity.API.Extensions;

public static class IdentityServerExtensions
{
    public static IServiceCollection AddIdentityServerConfiguration(
        this IServiceCollection services, IConfiguration configuration)
    {
        // Validated when the host starts. The password is optional: DBInitializer skips an account
        // without one, with a warning, until an operator sets it.
        services.AddSeedUsersOptions(configuration);

        services.AddScoped<IDBInitializer, DBInitializer>();
        services.AddCacheManager();
        services.AddScoped<UserProfileCache>();
        services.AddScoped<IProfileService, ProfileService>();

        var identityResources = configuration.GetSection("IdentityServer:IdentityResources").Get<List<IdentityResource>>() ?? new();
        var apiScopes = configuration.GetSection("IdentityServer:ApiScopes").Get<List<ApiScope>>() ?? new();
        var clients = configuration.GetSection("IdentityServer:Clients").Get<List<Client>>() ?? new();

        // One API resource per business API, each holding the mango scope: a token granted mango
        // names every API in "aud", and each API accepts only tokens naming its own audience. Built
        // from the shared constants, not sd.json, so the names cannot drift from what the APIs and
        // OpenIdentity.App use.
        var apiResources = ApiAudiences.All
            .Select(audience => new ApiResource(audience) { Scopes = { JwtAuthenticationExtensions.MangoScope } })
            .ToList();

        foreach (var client in clients)
        {
            foreach (var secret in client.ClientSecrets)
            {
                secret.Value = secret.Value.ToSha256();
            }
        }

        services.AddIdentityServer(options =>
        {
            options.Events.RaiseErrorEvents = true;
            options.Events.RaiseInformationEvents = true;
            options.Events.RaiseFailureEvents = true;
            options.Events.RaiseSuccessEvents = true;
            options.EmitStaticAudienceClaim = true;
        })
        .AddInMemoryIdentityResources(identityResources)
        .AddInMemoryApiScopes(apiScopes)
        .AddInMemoryApiResources(apiResources)
        .AddInMemoryClients(clients)
        .AddAspNetIdentity<ApplicationUser>()
        .AddProfileService<ProfileService>()
        .AddDeveloperSigningCredential();

        return services;
    }
}
