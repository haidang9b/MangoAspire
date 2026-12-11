using Mango.Core.Auth;
using Mango.Core.Options;
using Microsoft.Extensions.Options;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace OpenIdentity.App.Data;

public class DbInitializer(
    UserManager<ApplicationUser> userManager,
    RoleManager<IdentityRole> roleManager,
    IOpenIddictApplicationManager applicationManager,
    IOpenIddictScopeManager scopeManager,
    IOptions<SeedUsersOptions> seedUsers,
    IOptions<OpenIddictClientsOptions> clients,
    ILogger<DbInitializer> logger) : IDbInitializer
{
    // UserManager and RoleManager take no token; the OpenIddict managers do.
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await SeedRolesAndUsersAsync();
        await SeedScopesAsync(cancellationToken);
        await SeedClientsAsync(cancellationToken);
    }

    // -------------------------------------------------------
    //  Roles & Users
    // -------------------------------------------------------
    private async Task SeedRolesAndUsersAsync()
    {
        var admin = seedUsers.Value.Admin;
        var customer = seedUsers.Value.Customer;

        // Create roles if they don't exist
        if (!await roleManager.RoleExistsAsync(admin.Role))
        {
            await roleManager.CreateAsync(new IdentityRole(admin.Role));
        }

        if (!await roleManager.RoleExistsAsync(customer.Role))
        {
            await roleManager.CreateAsync(new IdentityRole(customer.Role));
        }

        await CreateSeedUserAsync(admin, nameof(SeedUsersOptions.Admin));
        await CreateSeedUserAsync(customer, nameof(SeedUsersOptions.Customer));
    }

    private async Task CreateSeedUserAsync(SeedUserOptions seedUser, string account)
    {
        // An existing account is never touched. It is looked up by both keys: an Id or a user name
        // that already belongs to a different account means the settings no longer match the
        // database (a renamed seed user, or the name registered by someone else); creating it would
        // clash on a key and stop the provider on every start.
        var byName = await userManager.FindByNameAsync(seedUser.UserName);
        var byId = await userManager.FindByIdAsync(seedUser.Id);
        if (byName is not null && string.Equals(byName.Id, seedUser.Id, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (byName is not null || byId is not null)
        {
            logger.LogWarning(
                "Seed user {UserName} was not created: its Id or user name already belongs to another account. Check {SettingKey}.",
                seedUser.UserName, $"{SeedUsersOptions.SectionName}:{account}");
            return;
        }

        // The passwords live in appsettings.Development.json only (SEC-CRED-001), so elsewhere the
        // account is not created until an operator sets one.
        if (string.IsNullOrWhiteSpace(seedUser.Password))
        {
            logger.LogWarning(
                "Seed user {UserName} was not created: {SettingKey} is not set.",
                seedUser.UserName, $"{SeedUsersOptions.SectionName}:{account}:Password");
            return;
        }

        var user = new ApplicationUser
        {
            Id = seedUser.Id,
            UserName = seedUser.UserName,
            Email = seedUser.Email,
            EmailConfirmed = true,
            PhoneNumber = seedUser.PhoneNumber,
            Name = seedUser.FullName
        };

        var result = await userManager.CreateAsync(user, seedUser.Password);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"Failed to create seed user '{seedUser.UserName}': {string.Join(", ", result.Errors.Select(e => e.Description))}");
        }

        await userManager.AddToRoleAsync(user, seedUser.Role);
        // No stored role claim: tokens take roles from role membership (BUGHUNT-001).
        await userManager.AddClaimsAsync(user,
        [
            new Claim(Claims.Name, user.Name!),
            new Claim(Claims.Email, user.Email!)
        ]);
    }

    // -------------------------------------------------------
    //  OpenIddict Scopes (Resources)
    // -------------------------------------------------------
    private async Task SeedScopesAsync(CancellationToken cancellationToken)
    {
        if (await scopeManager.FindByNameAsync("openid", cancellationToken) == null)
        {
            await scopeManager.CreateAsync(new OpenIddictScopeDescriptor
            {
                Name = "openid",
                DisplayName = "OpenID"
            }, cancellationToken);
        }

        if (await scopeManager.FindByNameAsync("profile", cancellationToken) == null)
        {
            await scopeManager.CreateAsync(new OpenIddictScopeDescriptor
            {
                Name = "profile",
                DisplayName = "User Profile"
            }, cancellationToken);
        }

        if (await scopeManager.FindByNameAsync("email", cancellationToken) == null)
        {
            await scopeManager.CreateAsync(new OpenIddictScopeDescriptor
            {
                Name = "email",
                DisplayName = "User Email"
            }, cancellationToken);
        }

        if (await scopeManager.FindByNameAsync("offline_access", cancellationToken) == null)
        {
            await scopeManager.CreateAsync(new OpenIddictScopeDescriptor
            {
                Name = "offline_access",
                DisplayName = "Offline Access"
            }, cancellationToken);
        }

        // The mango scope's resources are every API's audience (ApiAudiences), the same set
        // AuthorizationController puts in user tokens.
        var mangoScope = await scopeManager.FindByNameAsync("mango", cancellationToken);
        if (mangoScope == null)
        {
            var descriptor = new OpenIddictScopeDescriptor
            {
                Name = "mango",
                DisplayName = "API Access"
            };
            descriptor.Resources.UnionWith(ApiAudiences.All);
            await scopeManager.CreateAsync(descriptor, cancellationToken);
        }
        else
        {
            // Databases seeded before SEC-AUTH-002 hold the single resource "mango".
            await SetResourcesAsync(mangoScope, ApiAudiences.All, cancellationToken);
        }

        if (await scopeManager.FindByNameAsync("roles", cancellationToken) == null)
        {
            await scopeManager.CreateAsync(new OpenIddictScopeDescriptor
            {
                Name = "roles",
                DisplayName = "User Roles"
            }, cancellationToken);
        }
    }

    // -------------------------------------------------------
    //  OpenIddict Clients (Applications)
    // -------------------------------------------------------
    private async Task SeedClientsAsync(CancellationToken cancellationToken)
    {
        var web = clients.Value.MangoWeb;
        var machine = clients.Value.MangoServices;
        var spa = clients.Value.MangoSpa;

        // Mango Web — Authorization Code + PKCE
        if (await applicationManager.FindByClientIdAsync(web.ClientId, cancellationToken) == null)
        {
            await applicationManager.CreateAsync(new OpenIddictApplicationDescriptor
            {
                ClientId = web.ClientId,
                ClientSecret = web.ClientSecret,
                DisplayName = "Mango Web",
                ConsentType = ConsentTypes.Implicit,
                Permissions =
                {
                    Permissions.Endpoints.Authorization,
                    Permissions.Endpoints.EndSession,
                    Permissions.Endpoints.Token,
                    Permissions.GrantTypes.AuthorizationCode,
                    Permissions.GrantTypes.RefreshToken,
                    Permissions.ResponseTypes.Code,
                    Permissions.Prefixes.Scope + "openid",
                    Permissions.Scopes.Email,
                    Permissions.Scopes.Profile,
                    Permissions.Scopes.Roles,
                    Permissions.Prefixes.Scope + "mango",
                    Permissions.Prefixes.Scope + "roles"
                },
                RedirectUris = { new Uri(web.RedirectUri) },
                PostLogoutRedirectUris = { new Uri(web.PostLogoutUri) },
                Requirements = { Requirements.Features.ProofKeyForCodeExchange }
            }, cancellationToken);
        }

        // Mango Services — Client Credentials (machine-to-machine)
        if (await applicationManager.FindByClientIdAsync(machine.ClientId, cancellationToken) == null)
        {
            await applicationManager.CreateAsync(new OpenIddictApplicationDescriptor
            {
                ClientId = machine.ClientId,
                ClientSecret = machine.ClientSecret,
                DisplayName = "Mango Services (M2M)",
                Permissions =
                {
                    Permissions.Endpoints.Token,
                    Permissions.GrantTypes.ClientCredentials,
                    Permissions.Prefixes.Scope + "mango"
                }
            }, cancellationToken);
        }

        // Mango SPA — Authorization Code + PKCE (public client)
        var spaClient = await applicationManager.FindByClientIdAsync(spa.ClientId, cancellationToken);
        if (spaClient != null)
        {
            // Databases seeded before SEC-SPA-001 lack the permission the SPA needs to revoke
            // its tokens on sign-out.
            await AddMissingPermissionAsync(spaClient, Permissions.Endpoints.Revocation, cancellationToken);
        }
        else
        {
            await applicationManager.CreateAsync(new OpenIddictApplicationDescriptor
            {
                ClientId = spa.ClientId,
                DisplayName = "Mango SPA",
                ConsentType = ConsentTypes.Implicit,
                ClientType = ClientTypes.Public,
                Permissions =
                {
                    Permissions.Endpoints.Authorization,
                    Permissions.Endpoints.EndSession,
                    Permissions.Endpoints.Token,
                    Permissions.Endpoints.Revocation,
                    Permissions.GrantTypes.AuthorizationCode,
                    Permissions.GrantTypes.RefreshToken,
                    Permissions.ResponseTypes.Code,
                    Permissions.Prefixes.Scope + "openid",
                    Permissions.Scopes.Profile,
                    Permissions.Scopes.Email,
                    Permissions.Scopes.Roles,
                    Permissions.Prefixes.Scope + "mango",
                    Permissions.Prefixes.Scope + "offline_access"
                },
                RedirectUris =
                {
                    new Uri(spa.RedirectUri),
                    new Uri(spa.SilentRedirectUri)
                },
                PostLogoutRedirectUris = { new Uri(spa.PostLogoutUri) },
                Requirements = { Requirements.Features.ProofKeyForCodeExchange }
            }, cancellationToken);
        }
    }

    /// <summary>Makes the scope's resources exactly <paramref name="resources"/>, writing only on a difference.</summary>
    private async Task SetResourcesAsync(object scope, IReadOnlyCollection<string> resources, CancellationToken cancellationToken)
    {
        var current = await scopeManager.GetResourcesAsync(scope, cancellationToken);
        if (current.Length == resources.Count && resources.All(current.Contains))
        {
            return;
        }

        var descriptor = new OpenIddictScopeDescriptor();
        await scopeManager.PopulateAsync(descriptor, scope, cancellationToken);
        descriptor.Resources.Clear();
        descriptor.Resources.UnionWith(resources);
        await scopeManager.UpdateAsync(scope, descriptor, cancellationToken);
    }

    private async Task AddMissingPermissionAsync(object application, string permission, CancellationToken cancellationToken)
    {
        if (await applicationManager.HasPermissionAsync(application, permission, cancellationToken))
        {
            return;
        }

        var descriptor = new OpenIddictApplicationDescriptor();
        await applicationManager.PopulateAsync(descriptor, application, cancellationToken);
        descriptor.Permissions.Add(permission);
        await applicationManager.UpdateAsync(application, descriptor, cancellationToken);
    }
}
