using ChatAgent.App.Extensions;
using Mango.Core.Auth;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Shouldly;

namespace ChatAgent.App.Tests.Extensions;

/// <summary>
/// SEC-AUTH-002: ChatAgent.App validates the audience of every bearer token and accepts only its own,
/// so a token issued for another API, or with no API audience, gets 401.
/// </summary>
public class JwtAudienceRegistrationTests
{
    [Fact]
    public void AddServices_When_Registered_Then_AcceptsOnlyTheChatAgentAudience()
    {
        // Arrange
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:chatagentdb"] = "Host=localhost;Database=chatagentdb",
                ["AIAgent:ApiUrl"] = "https://openai.test",
                ["AIAgent:ApiKey"] = "unused",
                ["AIAgent:ModelId"] = "unused",
                ["ServiceUrls:CouponsApi"] = "https://coupons-api",
                ["ServiceUrls:ShoppingCartApi"] = "https://shoppingcart-api",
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
        parameters.ValidAudience.ShouldBe(ApiAudiences.ChatAgent);
    }
}
