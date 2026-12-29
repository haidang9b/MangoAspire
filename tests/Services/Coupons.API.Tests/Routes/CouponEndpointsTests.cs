using System.Text;
using Coupons.API.Extensions;
using Coupons.API.Routes;
using Mango.Infrastructure.Extensions;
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
    public async Task MapCouponEndpoints_When_CreatingACouponWithTwoInvalidFields_Then_Answers400WithBothErrors()
    {
        // Arrange - REFACTOR-VALIDATION-001: the service's own pipeline and validators, because the route
        // builds its Location header from the code, which here is null. Validation stops the command
        // before the transaction, so no database is reached.
        var builder = WebApplication.CreateSlimBuilder();
        builder.Configuration["ConnectionStrings:coupondb"] = "Host=localhost;Database=coupondb";
        builder.Services.AddServices(builder.Configuration);
        await using var app = builder.Build();
        app.MapCouponEndpoints();
        await using var scope = app.Services.CreateAsyncScope();

        var body = Encoding.UTF8.GetBytes("""{"code":null,"discountAmount":0}""");
        var httpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        httpContext.Request.Method = HttpMethods.Post;
        httpContext.Request.ContentType = "application/json";
        httpContext.Request.ContentLength = body.Length;
        httpContext.Request.Body = new MemoryStream(body);
        httpContext.Features.Set<IHttpRequestBodyDetectionFeature>(new RequestHasBody());
        httpContext.Response.Body = new MemoryStream();

        // Act
        await FindEndpoint(app, "POST", "/api/coupons/").RequestDelegate!(httpContext);

        // Assert
        httpContext.Response.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        httpContext.Response.Body.Position = 0;
        (await new StreamReader(httpContext.Response.Body).ReadToEndAsync())
            .ShouldBe(
                """{"data":"","isError":true,"errorMessage":"'Code' must not be empty.","validationErrors":[""" +
                """{"field":"code","message":"'Code' must not be empty."},""" +
                """{"field":"discountAmount","message":"'Discount Amount' must be greater than '0'."}]}""");
    }

    /// <summary>DefaultHttpContext says a request has no body unless a server feature says otherwise.</summary>
    private sealed class RequestHasBody : IHttpRequestBodyDetectionFeature
    {
        public bool CanHaveBody => true;
    }

    private static RouteEndpoint FindEndpoint(string method, string pattern)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddSingleton(Mock.Of<ISender>());
        var app = builder.Build();

        app.MapCouponEndpoints();

        return FindEndpoint(app, method, pattern);
    }

    private static RouteEndpoint FindEndpoint(IEndpointRouteBuilder app, string method, string pattern)
    {
        var endpoints = app.DataSources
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
