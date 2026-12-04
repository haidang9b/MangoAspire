using Coupons.API.Routes;
using Mango.Infrastructure.Extensions;
using Mediator.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Coupons.API.Tests.Routes;

/// <summary>
/// Maps the coupon routes on a bare app and reads their metadata, so a write endpoint that loses its
/// admin requirement fails here rather than in production.
/// </summary>
public class CouponEndpointsTests
{
    [Theory]
    [InlineData("GET", "/api/coupons/")]
    [InlineData("POST", "/api/coupons/")]
    [InlineData("PUT", "/api/coupons/{id:guid}")]
    [InlineData("PUT", "/api/coupons/{id:guid}/status")]
    public void MapCouponEndpoints_When_AdminEndpoint_Then_RequiresAdminPolicy(string method, string pattern)
    {
        // Arrange
        var endpoint = FindEndpoint(method, pattern);

        // Act
        var policies = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(a => a.Policy);

        // Assert
        policies.ShouldContain(AuthorizationOptionsExtensions.AdminPolicy);
    }

    [Fact]
    public void MapCouponEndpoints_When_LookupByCode_Then_StaysAnonymous()
    {
        // Arrange
        var endpoint = FindEndpoint("GET", "/api/coupons/{code}");

        // Act
        var authorizeData = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();

        // Assert
        authorizeData.ShouldBeEmpty();
    }

    private static RouteEndpoint FindEndpoint(string method, string pattern)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddSingleton(Mock.Of<ISender>());
        var app = builder.Build();

        app.MapCouponEndpoints();

        var endpoints = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .ToList();

        return endpoints.SingleOrDefault(e =>
                e.RoutePattern.RawText == pattern
                && (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains(method) ?? false))
            ?? throw new InvalidOperationException(
                $"No {method} {pattern}. Mapped: {string.Join(", ", endpoints.Select(e => e.RoutePattern.RawText))}");
    }
}
