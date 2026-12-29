using Mediator.Abstractions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using ShoppingCart.API.Extensions;
using ShoppingCart.API.Routes;
using System.Text;
using System.Text.Json;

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

    [Theory]
    // These two routes wrap the body in their command; the answer names what the client sent.
    [InlineData("POST", "/api/carts/checkout",
        """{"firstName":"Ada","lastName":"Lovelace","email":"not-an-email","phone":"","cardNumber":"4111111111111111","cvv":"737","expiryMonthYear":"12/30"}""",
        "email,phone")]
    [InlineData("POST", "/api/carts/", """{"productId":"44444444-0000-0000-0000-000000000001","count":0}""", "count")]
    // Here the client sends the wrapper itself.
    [InlineData("PUT", "/api/carts/", """{"cart":{"productId":"44444444-0000-0000-0000-000000000001","count":0}}""", "cart.count")]
    public async Task MapCartApi_When_TheBodyIsInvalid_Then_NamesTheFieldsAsTheClientSentThem(
        string method, string pattern, string json, string expectedFields)
    {
        // Arrange - REFACTOR-VALIDATION-001: the service's own pipeline and validators. Validation stops
        // the command before the transaction, so no database or Coupons.API is reached.
        var builder = WebApplication.CreateSlimBuilder();
        builder.Configuration["ConnectionStrings:shoppingcartdb"] = "Host=localhost;Database=shoppingcartdb";
        builder.Configuration["ServiceUrls:CouponsApi"] = "https://coupons-api";
        builder.Configuration["ServiceUrls:IdentityApp"] = "https://identity-app";
        builder.Services.AddServices(builder.Configuration);
        await using var app = builder.Build();
        app.MapCartApi();
        await using var scope = app.Services.CreateAsyncScope();

        var endpoint = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText == pattern
                && e.Metadata.GetRequiredMetadata<IHttpMethodMetadata>().HttpMethods.Single() == method);
        var body = Encoding.UTF8.GetBytes(json);
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.Method = method;
        context.Request.ContentType = "application/json";
        context.Request.ContentLength = body.Length;
        context.Request.Body = new MemoryStream(body);
        context.Features.Set<IHttpRequestBodyDetectionFeature>(new RequestHasBody());
        context.Response.Body = new MemoryStream();

        // Act
        await endpoint.RequestDelegate!(context);

        // Assert
        context.Response.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        context.Response.Body.Position = 0;
        using var answer = await JsonDocument.ParseAsync(context.Response.Body);
        answer.RootElement.TryGetProperty("validationErrors", out var errors).ShouldBeTrue();
        string.Join(',', errors.EnumerateArray().Select(e => e.GetProperty("field").GetString())).ShouldBe(expectedFields);
    }

    /// <summary>DefaultHttpContext says a request has no body unless a server feature says otherwise.</summary>
    private sealed class RequestHasBody : IHttpRequestBodyDetectionFeature
    {
        public bool CanHaveBody => true;
    }
}
