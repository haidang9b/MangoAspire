using Mediator.Abstractions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using ShoppingCart.API.Routes;

namespace ShoppingCart.API.Tests.Routes;

public class CartEndpointsTests
{
    [Fact]
    public async Task MapCartApi_When_CouponRemoved_Then_SendsTheSignedInUsersId()
    {
        // Arrange - REFACTOR-VSA-001: the route, not the request, supplies RemoveCoupon's user id.
        var sender = new Mock<ISender>();
        sender.Setup(s => s.SendAsync(It.IsAny<IRequest<ResultModel<bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResultModel<bool>.Create(true));
        var userContext = new Mock<ICurrentUserContext>();
        userContext.Setup(c => c.UserId).Returns("user-a");

        var builder = WebApplication.CreateBuilder();
        builder.Services.AddSingleton(sender.Object);
        builder.Services.AddSingleton(userContext.Object);
        await using var app = builder.Build();
        app.MapCartApi();

        var endpoint = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText == "/api/carts/coupon"
                && e.Metadata.GetRequiredMetadata<IHttpMethodMetadata>().HttpMethods.Single() == HttpMethods.Delete);
        var context = new DefaultHttpContext { RequestServices = app.Services };
        context.Response.Body = new MemoryStream();

        // Act
        await endpoint.RequestDelegate!(context);

        // Assert
        context.Response.StatusCode.ShouldBe(StatusCodes.Status200OK);
        sender.Verify(s => s.SendAsync(
            It.Is<IRequest<ResultModel<bool>>>(r => r is RemoveCoupon.Command && ((RemoveCoupon.Command)r).UserId == "user-a"),
            It.IsAny<CancellationToken>()), Times.Once);
    }
}
