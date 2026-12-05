using System.Reflection;
using Mango.Core.Auth;
using Mango.Infrastructure.Extensions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace Mango.Infrastructure.Tests.Auth;

/// <summary>
/// SEC-AUTH-002: every API registers <c>AddMangoJwtAuthentication()</c> with its own audience, and
/// rejects a token whose <c>aud</c> does not name it. Each case runs once per API audience, through
/// the real authentication and authorization middleware (<see cref="JwtTestPipeline"/>).
/// </summary>
public class JwtAudienceValidationTests
{
    public static IEnumerable<object[]> Audiences => ApiAudiences.All.Select(audience => new object[] { audience });

    private static readonly Endpoint ApiScopeEndpoint = JwtTestPipeline.Endpoint(new AuthorizeAttribute(AuthPolicies.ApiScope));

    [Theory]
    [MemberData(nameof(Audiences))]
    public async Task AddMangoJwtAuthentication_When_TokenNamesOnlyThisApi_Then_LetsItThrough(string audience)
    {
        // Arrange
        var token = JwtTestPipeline.CreateToken([audience]);

        // Act
        var status = await JwtTestPipeline.SendAsync(audience, ApiScopeEndpoint, token);

        // Assert
        status.ShouldBe(StatusCodes.Status200OK);
    }

    [Theory]
    [MemberData(nameof(Audiences))]
    public async Task AddMangoJwtAuthentication_When_TokenNamesEveryApi_Then_LetsItThrough(string audience)
    {
        // Arrange - what both providers issue to the SPA and Mango.Web, and what services forward.
        var token = JwtTestPipeline.CreateToken(ApiAudiences.All);

        // Act
        var status = await JwtTestPipeline.SendAsync(audience, ApiScopeEndpoint, token);

        // Assert
        status.ShouldBe(StatusCodes.Status200OK);
    }

    [Theory]
    [MemberData(nameof(Audiences))]
    public async Task AddMangoJwtAuthentication_When_TokenNamesOnlyOtherApis_Then_Returns401(string audience)
    {
        // Arrange - correctly signed, mango scope included, but issued for the other APIs.
        var token = JwtTestPipeline.CreateToken(ApiAudiences.All.Where(other => other != audience).ToArray());

        // Act
        var status = await JwtTestPipeline.SendAsync(audience, ApiScopeEndpoint, token);

        // Assert
        status.ShouldBe(StatusCodes.Status401Unauthorized);
    }

    [Theory]
    [MemberData(nameof(Audiences))]
    public async Task AddMangoJwtAuthentication_When_TokenHasNoAudience_Then_Returns401(string audience)
    {
        // Arrange - the shape of an OpenIddict client-credentials token: mango scope, no resources.
        var token = JwtTestPipeline.CreateToken([]);

        // Act
        var status = await JwtTestPipeline.SendAsync(audience, ApiScopeEndpoint, token);

        // Assert
        status.ShouldBe(StatusCodes.Status401Unauthorized);
    }

    [Theory]
    [MemberData(nameof(Audiences))]
    public async Task AddMangoJwtAuthentication_When_TokenNamesOnlyTheProviderStaticAudience_Then_Returns401(string audience)
    {
        // Arrange - Duende's static audience alone: a token from before the API resources existed,
        // or one for a client without the mango scope.
        var token = JwtTestPipeline.CreateToken([$"{JwtTestPipeline.Issuer}/resources"]);

        // Act
        var status = await JwtTestPipeline.SendAsync(audience, ApiScopeEndpoint, token);

        // Assert
        status.ShouldBe(StatusCodes.Status401Unauthorized);
    }

    [Fact]
    public async Task AddMangoJwtAuthentication_When_TokenForThisApiLacksMangoScope_Then_Returns403()
    {
        // Arrange
        var token = JwtTestPipeline.CreateToken([ApiAudiences.Products], scope: "openid profile");

        // Act
        var status = await JwtTestPipeline.SendAsync(ApiAudiences.Products, ApiScopeEndpoint, token);

        // Assert
        status.ShouldBe(StatusCodes.Status403Forbidden);
    }

    [Fact]
    public async Task AddMangoJwtAuthentication_When_NoToken_Then_Returns401()
    {
        // Arrange - nothing to arrange: no Authorization header.

        // Act
        var status = await JwtTestPipeline.SendAsync(ApiAudiences.Products, ApiScopeEndpoint, token: null);

        // Assert
        status.ShouldBe(StatusCodes.Status401Unauthorized);
    }

    [Fact]
    public void AddMangoJwtAuthentication_When_Registered_Then_ValidatesTheGivenAudienceOnly()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddLogging();

        // Act
        services.AddMangoJwtAuthentication(new ConfigurationBuilder().Build(), ApiAudiences.Coupons);
        using var provider = services.BuildServiceProvider();
        var parameters = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme).TokenValidationParameters;

        // Assert
        parameters.ValidateAudience.ShouldBeTrue();
        parameters.ValidAudience.ShouldBe(ApiAudiences.Coupons);
        parameters.ValidAudiences.ShouldBeNull();
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void AddMangoJwtAuthentication_When_AudienceIsBlank_Then_Throws(string audience)
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        var act = () => services.AddMangoJwtAuthentication(new ConfigurationBuilder().Build(), audience);

        // Assert
        Should.Throw<ArgumentException>(act);
    }

    [Fact]
    public void All_When_Listed_Then_HoldsEveryAudienceConstantOnce()
    {
        // Arrange - a new API's constant that is missing from All would get no resource in either
        // identity provider, so every call to that API would be refused.
        var constants = typeof(ApiAudiences).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral)
            .Select(field => (string)field.GetRawConstantValue()!)
            .ToList();

        // Act
        var all = ApiAudiences.All;

        // Assert
        all.ShouldBe(constants, ignoreOrder: true);
        all.Distinct().Count().ShouldBe(all.Count);
    }
}
