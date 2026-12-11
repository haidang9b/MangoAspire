using Mango.Core.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using OpenIdentity.App.Extensions;
using OpenIdentity.App.Models;
using Shouldly;

namespace OpenIdentity.App.Tests.Extensions;

/// <summary>
/// REFACTOR-CONFIG-001: OpenIdentity.App's seeded clients come from typed, validated options instead
/// of ten raw <c>OpenIddict:Clients:*</c> keys, and the seed accounts use the shared registration.
/// </summary>
public class OpenIdentitySeedOptionsTests
{
    [Theory]
    [InlineData("OpenIddict:Clients:MangoWeb:ClientSecret", null)]
    [InlineData("OpenIddict:Clients:MangoWeb:ClientSecret", "")]
    [InlineData("OpenIddict:Clients:MangoServices:ClientSecret", null)]
    [InlineData("OpenIddict:Clients:MangoWeb:ClientId", "")]
    [InlineData("OpenIddict:Clients:MangoSpa:ClientId", "")]
    [InlineData("OpenIddict:Clients:MangoServices:ClientId", "")]
    [InlineData("OpenIddict:Clients:MangoWeb:RedirectUri", "signin-oidc")]
    [InlineData("OpenIddict:Clients:MangoWeb:PostLogoutUri", "")]
    [InlineData("OpenIddict:Clients:MangoSpa:RedirectUri", "localhost:5173/callback")]
    [InlineData("OpenIddict:Clients:MangoSpa:SilentRedirectUri", "ftp://localhost/silent-callback")]
    [InlineData("OpenIddict:Clients:MangoSpa:PostLogoutUri", "/")]
    public async Task AddOpenIdentitySeedOptions_When_AClientSettingIsMissingOrMalformed_Then_StartThrowsNamingTheKey(string key, string? value)
    {
        // Arrange - the clients are nested objects, so this also proves that [ValidateObjectMembers]
        // makes ValidateDataAnnotations recurse into them.
        using var host = BuildHost(new() { [key] = value });

        // Act
        var exception = await Should.ThrowAsync<OptionsValidationException>(() => host.StartAsync());

        // Assert
        exception.Message.ShouldContain(key);
    }

    [Fact]
    public async Task AddOpenIdentitySeedOptions_When_ASeedAccountPasswordIsMissing_Then_ValidationPasses()
    {
        // Arrange - outside Development the passwords are not in any tracked file (BUGHUNT-001);
        // DbInitializer skips an account without one instead of the host refusing to start.
        using var host = BuildHost(new() { ["SeedUsers:Admin:Password"] = null, ["SeedUsers:Customer:Password"] = "" });

        // Act
        await host.Services.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(CancellationToken.None);

        // Assert
        host.Services.GetRequiredService<IOptions<SeedUsersOptions>>().Value.Admin.Password.ShouldBeEmpty();
    }

    [Fact]
    public async Task ValidateAsync_When_OnlyTheSecretsAreSet_Then_TheOtherValuesAreTheOldFallbacks()
    {
        // Arrange - appsettings.json without the AppHost's redirect URIs.
        using var host = BuildHost([]);

        // Act
        await host.Services.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(CancellationToken.None);
        var clients = host.Services.GetRequiredService<IOptions<OpenIddictClientsOptions>>().Value;

        // Assert - the inline fallbacks DbInitializer used before.
        clients.MangoWeb.ClientId.ShouldBe("mango");
        clients.MangoWeb.RedirectUri.ShouldBe("https://localhost:7002/signin-oidc");
        clients.MangoWeb.PostLogoutUri.ShouldBe("https://localhost:7002/signout-callback-oidc");
        clients.MangoServices.ClientId.ShouldBe("mango-services");
        clients.MangoSpa.ClientId.ShouldBe("mango-spa");
        clients.MangoSpa.RedirectUri.ShouldBe("http://localhost:5173/callback");
        clients.MangoSpa.SilentRedirectUri.ShouldBe("http://localhost:5173/silent-callback");
        clients.MangoSpa.PostLogoutUri.ShouldBe("http://localhost:5173");
        host.Services.GetRequiredService<IOptions<SeedUsersOptions>>().Value.Customer.Role.ShouldBe("Customer");
    }

    [Fact]
    public async Task ValidateAsync_When_TheAppHostSuppliesEndpointUris_Then_TheyAreUsed()
    {
        // Arrange - the AppHost's OpenIddict__Clients__* overrides.
        using var host = BuildHost(new()
        {
            ["OpenIddict:Clients:MangoWeb:RedirectUri"] = "https://localhost:7243/signin-oidc",
            ["OpenIddict:Clients:MangoSpa:PostLogoutUri"] = "http://localhost:5173",
        });

        // Act
        await host.Services.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(CancellationToken.None);

        // Assert
        host.Services.GetRequiredService<IOptions<OpenIddictClientsOptions>>().Value.MangoWeb.RedirectUri
            .ShouldBe("https://localhost:7243/signin-oidc");
    }

    private static IHost BuildHost(Dictionary<string, string?> overrides)
    {
        // OpenIdentity.App's seed accounts and client secrets (the passwords come from
        // appsettings.Development.json).
        var settings = new Dictionary<string, string?>
        {
            ["SeedUsers:Admin:Id"] = "a1111111-1111-1111-1111-111111111111",
            ["SeedUsers:Admin:UserName"] = "admin1@gmail.com",
            ["SeedUsers:Admin:Password"] = "Admin123*",
            ["SeedUsers:Admin:Role"] = "Admin",
            ["SeedUsers:Customer:Id"] = "c2222222-2222-2222-2222-222222222222",
            ["SeedUsers:Customer:UserName"] = "customer1@gmail.com",
            ["SeedUsers:Customer:Password"] = "Customer123*",
            ["SeedUsers:Customer:Role"] = "Customer",
            ["OpenIddict:Clients:MangoWeb:ClientSecret"] = "secret",
            ["OpenIddict:Clients:MangoServices:ClientSecret"] = "mango-services-secret",
        };
        foreach (var (key, value) in overrides)
        {
            // null means the key is absent, as in a file that does not set it.
            if (value is null)
            {
                settings.Remove(key);
            }
            else
            {
                settings[key] = value;
            }
        }

        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Services.AddOpenIdentitySeedOptions(builder.Configuration);
        return builder.Build();
    }
}
