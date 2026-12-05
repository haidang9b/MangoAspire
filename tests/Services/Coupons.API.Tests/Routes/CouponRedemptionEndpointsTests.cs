using System.Security.Claims;
using System.Text;
using Coupons.API.Dtos;
using Coupons.API.Routes;
using Mango.Core.Domain;
using Mediator.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Coupons.API.Tests.Routes;

/// <summary>
/// The redemption endpoint counts coupon uses, so it must require a caller, stay off the
/// gateway's public coupon route, and count the use for the caller only.
/// </summary>
public class CouponRedemptionEndpointsTests
{
    private readonly Mock<ISender> _senderMock = new();

    [Fact]
    public void MapCouponRedemptionEndpoints_When_Mapped_Then_RequiresAnAuthenticatedCaller()
    {
        // Arrange
        var (endpoint, _) = MapRedemptionEndpoint();

        // Act
        var authorizeData = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();

        // Assert - the default policy: any authenticated caller, here ShoppingCart forwarding the shopper.
        authorizeData.ShouldNotBeEmpty();
    }

    [Fact]
    public void MapCouponRedemptionEndpoints_When_Mapped_Then_SitsOutsideTheGatewaysCouponRoute()
    {
        // Arrange - the gateway forwards only /api/coupons/{**catch-all} to Coupons.API.
        var (endpoint, _) = MapRedemptionEndpoint();

        // Act
        var pattern = endpoint.RoutePattern.RawText!;

        // Assert
        pattern.ShouldBe("/api/coupon-redemptions");
        pattern.ShouldNotStartWith("/api/coupons/");
    }

    [Fact]
    public async Task MapCouponRedemptionEndpoints_When_BodyNamesAnotherUser_Then_CountsTheUseForTheTokenSubject()
    {
        // Arrange - a caller tries to spend someone else's per-customer allowance by naming them.
        RedeemCoupon.Command? sent = null;
        _senderMock
            .Setup(s => s.SendAsync(It.IsAny<RedeemCoupon.Command>(), It.IsAny<CancellationToken>()))
            .Callback<IRequest<ResultModel<CouponRedemptionDto>>, CancellationToken>((command, _) => sent = (RedeemCoupon.Command)command)
            .ReturnsAsync(ResultModel<CouponRedemptionDto>.Create(new CouponRedemptionDto { Code = "SAVE10", DiscountAmount = 10 }));
        var (endpoint, services) = MapRedemptionEndpoint();

        var body = Encoding.UTF8.GetBytes($$"""{"code":"SAVE10","cartId":"{{Guid.NewGuid()}}","subtotal":50,"userId":"victim"}""");
        var httpContext = new DefaultHttpContext { RequestServices = services };
        httpContext.Request.Method = HttpMethods.Post;
        httpContext.Request.ContentType = "application/json";
        httpContext.Request.ContentLength = body.Length;
        httpContext.Request.Body = new MemoryStream(body);
        httpContext.Features.Set<IHttpRequestBodyDetectionFeature>(new RequestHasBody());
        httpContext.Response.Body = new MemoryStream();
        httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, "token-subject")], authenticationType: "Bearer"));

        // Act
        await endpoint.RequestDelegate!(httpContext);

        // Assert
        httpContext.Response.Body.Position = 0;
        httpContext.Response.StatusCode.ShouldBe(StatusCodes.Status200OK, await new StreamReader(httpContext.Response.Body).ReadToEndAsync());
        sent.ShouldNotBeNull();
        sent.UserId.ShouldBe("token-subject");
        sent.Code.ShouldBe("SAVE10");
    }

    /// <summary>DefaultHttpContext says a request has no body unless a server feature says otherwise.</summary>
    private sealed class RequestHasBody : IHttpRequestBodyDetectionFeature
    {
        public bool CanHaveBody => true;
    }

    private (RouteEndpoint Endpoint, IServiceProvider Services) MapRedemptionEndpoint()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddSingleton(_senderMock.Object);
        // A binding failure throws with its reason instead of answering a bare 400.
        builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
        var app = builder.Build();

        app.MapCouponRedemptionEndpoints();

        var endpoint = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Single(e => e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains("POST") ?? false);

        return (endpoint, app.Services);
    }
}
