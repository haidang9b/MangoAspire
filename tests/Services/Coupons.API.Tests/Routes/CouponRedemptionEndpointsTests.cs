using Coupons.API.Routes;
using Mediator.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Coupons.API.Tests.Routes;

/// <summary>
/// The redemption endpoint counts coupon uses, so it must require a caller and stay off the
/// gateway's public coupon route.
/// </summary>
public class CouponRedemptionEndpointsTests
{
    [Fact]
    public void MapCouponRedemptionEndpoints_When_Mapped_Then_RequiresAnAuthenticatedCaller()
    {
        // Arrange
        var endpoint = FindRedemptionEndpoint();

        // Act
        var authorizeData = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();

        // Assert - the default policy: any authenticated caller, here ShoppingCart forwarding the shopper.
        authorizeData.ShouldNotBeEmpty();
    }

    [Fact]
    public void MapCouponRedemptionEndpoints_When_Mapped_Then_SitsOutsideTheGatewaysCouponRoute()
    {
        // Arrange - the gateway forwards only /api/coupons/{**catch-all} to Coupons.API.
        var endpoint = FindRedemptionEndpoint();

        // Act
        var pattern = endpoint.RoutePattern.RawText!;

        // Assert
        pattern.ShouldBe("/api/coupon-redemptions");
        pattern.ShouldNotStartWith("/api/coupons/");
    }

    private static RouteEndpoint FindRedemptionEndpoint()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddSingleton(Mock.Of<ISender>());
        var app = builder.Build();

        app.MapCouponRedemptionEndpoints();

        return ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Single(e => e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains("POST") ?? false);
    }
}
