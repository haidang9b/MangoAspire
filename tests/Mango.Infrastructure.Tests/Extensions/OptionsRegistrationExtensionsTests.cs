using Mango.Core.Auth;
using Mango.Core.Options;
using Mango.Infrastructure.Extensions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Mango.Infrastructure.Tests.Extensions;

/// <summary>
/// REFACTOR-CONFIG-001: the shared <c>ServiceUrls</c> and <c>SeedUsers</c> registrations stop the
/// host at startup with a message naming the key, and accept what the dev stack supplies.
/// </summary>
public class OptionsRegistrationExtensionsTests
{
    [Theory]
    [InlineData("identity-app")]
    [InlineData("")]
    [InlineData("ftp://identity-app")]
    [InlineData("/connect/token")]
    public async Task AddMangoJwtAuthentication_When_IdentityAppIsNotAnAbsoluteHttpUrl_Then_StartThrowsNamingTheKey(string value)
    {
        // Arrange
        using var host = BuildHost(new() { ["ServiceUrls:IdentityApp"] = value },
            (services, configuration) => services.AddMangoJwtAuthentication(configuration, ApiAudiences.Orders));

        // Act
        var exception = await Should.ThrowAsync<OptionsValidationException>(() => host.StartAsync());

        // Assert
        exception.Message.ShouldContain("ServiceUrls:IdentityApp");
    }

    [Theory]
    [InlineData("ServiceUrls:ProductsApi")]
    [InlineData("ServiceUrls:ShoppingCartApi")]
    [InlineData("ServiceUrls:CouponsApi")]
    [InlineData("ServiceUrls:IdentityApp")]
    [InlineData("ServiceUrls:OrdersApi")]
    [InlineData("ServiceUrls:ChatAgentApp")]
    public async Task AddServiceUrlsOptions_When_AUrlIsMalformed_Then_StartThrowsNamingTheKey(string key)
    {
        // Arrange
        using var host = BuildHost(new() { [key] = "not a url" },
            (services, configuration) => services.AddServiceUrlsOptions(configuration));

        // Act
        var exception = await Should.ThrowAsync<OptionsValidationException>(() => host.StartAsync());

        // Assert
        exception.Message.ShouldContain(key);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("https://localhost:5001")]
    [InlineData("http://identity.api:8080")]
    public async Task ValidateAsync_When_DefaultsOrAnEndpointUrl_Then_ServiceUrlsPass(string? identityApp)
    {
        // Arrange - the defaults (service discovery names), an AppHost endpoint, a docker-compose URL.
        Dictionary<string, string?> settings = identityApp is null ? [] : new() { ["ServiceUrls:IdentityApp"] = identityApp };
        using var host = BuildHost(settings,
            (services, configuration) => services.AddServiceUrlsOptions(configuration));

        // Act
        await host.Services.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(CancellationToken.None);

        // Assert
        host.Services.GetRequiredService<IOptions<ServiceUrlsOptions>>().Value.IdentityApp
            .ShouldBe(identityApp ?? "https://identity-app");
    }

    [Fact]
    public void AddMangoJwtAuthentication_When_IdentityAppIsConfigured_Then_TheAuthorityIsTheValidatedValue()
    {
        // Arrange
        using var host = BuildHost(new() { ["ServiceUrls:IdentityApp"] = "https://localhost:5001" },
            (services, configuration) => services.AddMangoJwtAuthentication(configuration, ApiAudiences.Orders));

        // Act
        var options = host.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);

        // Assert
        options.Authority.ShouldBe("https://localhost:5001");
    }

    [Fact]
    public void AddMangoJwtAuthentication_When_AuthorityIsHttpInDevelopment_Then_ResolvesBearerOptions()
    {
        // Arrange - docker-compose: Development containers, identity over plain http. No static
        // Configuration is set, so JwtBearer's post-configuration builds the metadata manager from
        // the authority, as it does on a real service's first request.
        using var host = BuildHost(new() { ["ServiceUrls:IdentityApp"] = "http://identity.api:8080" },
            (services, configuration) => services.AddMangoJwtAuthentication(configuration, ApiAudiences.Products),
            Environments.Development);

        // Act
        var options = host.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);

        // Assert
        options.RequireHttpsMetadata.ShouldBeFalse();
        options.ConfigurationManager.ShouldNotBeNull();
    }

    [Fact]
    public void AddMangoJwtAuthentication_When_AuthorityIsHttpInProduction_Then_RequiresHttpsMetadata()
    {
        // Arrange
        using var host = BuildHost(new() { ["ServiceUrls:IdentityApp"] = "http://identity.api:8080" },
            (services, configuration) => services.AddMangoJwtAuthentication(configuration, ApiAudiences.Products),
            Environments.Production);
        var monitor = host.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>();

        // Act
        var act = () => monitor.Get(JwtBearerDefaults.AuthenticationScheme);

        // Assert
        Should.Throw<InvalidOperationException>(act).Message.ShouldContain("HTTPS");
    }

    [Fact]
    public void AddServiceUrlsOptions_When_CalledByTwoRegistrations_Then_ValidatesOnce()
    {
        // Arrange - ShoppingCart and ChatAgent register it for their Refit clients and again through
        // AddMangoJwtAuthentication; a second validator would report every failure twice.
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();

        // Act
        services.AddServiceUrlsOptions(configuration);
        services.AddMangoJwtAuthentication(configuration, ApiAudiences.ShoppingCart);

        // Assert
        services.Count(descriptor => descriptor.ServiceType == typeof(IValidateOptions<ServiceUrlsOptions>))
            .ShouldBe(1);
    }

    [Theory]
    [InlineData("Admin", "Id")]
    [InlineData("Admin", "UserName")]
    [InlineData("Admin", "Role")]
    [InlineData("Customer", "Id")]
    [InlineData("Customer", "Role")]
    public async Task AddSeedUsersOptions_When_AnAccountFieldIsMissing_Then_StartThrowsNamingTheExactKey(string account, string field)
    {
        // Arrange - the message names the key an operator searches for, e.g. SeedUsers:Admin:Role.
        using var host = BuildHost(SeedUsers(new() { [$"SeedUsers:{account}:{field}"] = "" }),
            (services, configuration) => services.AddSeedUsersOptions(configuration));

        // Act
        var exception = await Should.ThrowAsync<OptionsValidationException>(() => host.StartAsync());

        // Assert
        exception.Message.ShouldContain($"SeedUsers:{account}:{field} is required.");
        exception.Failures.ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("Customer")]
    public async Task AddSeedUsersOptions_When_AnAccountPasswordIsMissing_Then_ValidationPasses(string account)
    {
        // Arrange - BUGHUNT-001: passwords live only in appsettings.Development.json; outside
        // Development the seeders skip an account without one, so start-up must not refuse it.
        using var host = BuildHost(SeedUsers(new() { [$"SeedUsers:{account}:Password"] = "" }),
            (services, configuration) => services.AddSeedUsersOptions(configuration));

        // Act
        await Should.NotThrowAsync(
            () => host.Services.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(CancellationToken.None));

        // Assert
        var options = host.Services.GetRequiredService<IOptions<SeedUsersOptions>>().Value;
        (account == "Admin" ? options.Admin : options.Customer).Password.ShouldBeEmpty();
    }

    [Fact]
    public async Task ValidateAsync_When_TheIdentityProvidersSeedAccounts_Then_SeedUsersPass()
    {
        // Arrange
        using var host = BuildHost(SeedUsers([]),
            (services, configuration) => services.AddSeedUsersOptions(configuration));

        // Act
        await host.Services.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(CancellationToken.None);

        // Assert
        host.Services.GetRequiredService<IOptions<SeedUsersOptions>>().Value.Admin.Role.ShouldBe("Admin");
    }

    /// <summary>The seed accounts in Identity.API's and OpenIdentity.App's appsettings.json.</summary>
    private static Dictionary<string, string?> SeedUsers(Dictionary<string, string?> overrides)
    {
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
        };
        foreach (var (key, value) in overrides)
        {
            settings[key] = value;
        }

        return settings;
    }

    private static IHost BuildHost(
        Dictionary<string, string?> settings,
        Action<IServiceCollection, IConfiguration> register,
        string? environmentName = null)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            DisableDefaults = true,
            EnvironmentName = environmentName
        });
        builder.Configuration.AddInMemoryCollection(settings);
        register(builder.Services, builder.Configuration);
        return builder.Build();
    }
}
