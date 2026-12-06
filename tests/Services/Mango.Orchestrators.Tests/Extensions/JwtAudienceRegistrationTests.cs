using Mango.Core.Auth;
using Mango.Orchestrators.Extensions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Mango.Orchestrators.Tests.Extensions;

/// <summary>
/// SEC-AUTH-002: Mango.Orchestrators validates the audience of every bearer token and accepts only its own,
/// so a token issued for another API, or with no API audience, gets 401.
/// </summary>
public class JwtAudienceRegistrationTests
{
    [Fact]
    public void AddServices_When_Registered_Then_AcceptsOnlyTheOrchestratorsAudience()
    {
        // Arrange
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:sagaorchestratorsdb"] = "Host=localhost;Database=sagaorchestratorsdb",
                ["ServiceUrls:IdentityApp"] = "https://identity-app",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();

        // Act
        services.AddServices(configuration);
        using var provider = services.BuildServiceProvider();
        var parameters = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme).TokenValidationParameters;

        // Assert
        parameters.ValidateAudience.ShouldBeTrue();
        parameters.ValidAudience.ShouldBe(ApiAudiences.Orchestrators);
    }
}
