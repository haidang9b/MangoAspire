using Mango.Core.Auth;
using Mango.Infrastructure.Tests.Auth;
using Mediator.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Orders.API.Routes;

namespace Orders.API.Tests.Routes;

/// <summary>
/// SEC-AUTH-002: Orders used the default policy, so any signed-in token got in, with or without the
/// <c>mango</c> scope. The pipeline cases run the real route metadata through the real
/// authentication and authorization middleware with Orders' audience.
/// </summary>
public class OrderEndpointsTests
{
    public static IEnumerable<object[]> Routes =>
    [
        ["/api/orders/"],
        ["/api/orders/{id:guid}"]
    ];

    [Theory]
    [MemberData(nameof(Routes))]
    public void MapOrdersApi_When_Mapped_Then_RouteRequiresApiScope(string pattern)
    {
        // Arrange
        var endpoint = FindEndpoint(pattern);

        // Act
        var policies = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(data => data.Policy);

        // Assert
        endpoint.Metadata.GetMetadata<IAllowAnonymous>().ShouldBeNull();
        policies.ShouldContain(AuthPolicies.ApiScope);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task MapOrdersApi_When_TokenForOrdersLacksMangoScope_Then_Returns403(string pattern)
    {
        // Arrange
        var token = JwtTestPipeline.CreateToken([ApiAudiences.Orders], scope: "openid profile");

        // Act
        var status = await JwtTestPipeline.SendAsync(ApiAudiences.Orders, FindEndpoint(pattern), token);

        // Assert
        status.ShouldBe(StatusCodes.Status403Forbidden);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task MapOrdersApi_When_TokenIsForAnotherApi_Then_Returns401(string pattern)
    {
        // Arrange
        var token = JwtTestPipeline.CreateToken([ApiAudiences.Products]);

        // Act
        var status = await JwtTestPipeline.SendAsync(ApiAudiences.Orders, FindEndpoint(pattern), token);

        // Assert
        status.ShouldBe(StatusCodes.Status401Unauthorized);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task MapOrdersApi_When_NoToken_Then_Returns401(string pattern)
    {
        // Arrange - nothing to arrange: no Authorization header.

        // Act
        var status = await JwtTestPipeline.SendAsync(ApiAudiences.Orders, FindEndpoint(pattern), token: null);

        // Assert
        status.ShouldBe(StatusCodes.Status401Unauthorized);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task MapOrdersApi_When_UserTokenHasMangoScope_Then_LetsItThrough(string pattern)
    {
        // Arrange - the SPA's token: every API audience and the mango scope.
        var token = JwtTestPipeline.CreateToken(ApiAudiences.All);

        // Act
        var status = await JwtTestPipeline.SendAsync(ApiAudiences.Orders, FindEndpoint(pattern), token);

        // Assert
        status.ShouldBe(StatusCodes.Status200OK);
    }

    private static RouteEndpoint FindEndpoint(string pattern)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddSingleton(Mock.Of<ISender>());
        var app = builder.Build();

        app.MapOrdersApi();

        var endpoints = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .ToList();

        return endpoints.SingleOrDefault(e => e.RoutePattern.RawText == pattern)
            ?? throw new InvalidOperationException(
                $"No {pattern}. Mapped: {string.Join(", ", endpoints.Select(e => e.RoutePattern.RawText))}");
    }
}
