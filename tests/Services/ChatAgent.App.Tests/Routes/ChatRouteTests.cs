using System.Text;
using ChatAgent.App.Dtos;
using ChatAgent.App.Routes;
using ChatAgent.App.Services.Interfaces;
using Mango.Core.Auth;
using Mango.Core.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Shouldly;
using System.Text.Json;

namespace ChatAgent.App.Tests.Routes;

public class ChatRouteTests
{
    private static WebApplication BuildApp()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddAuthorization();
        builder.Services.AddRateLimiter(_ => { });
        builder.Services.AddProblemDetails();
        // Registered so parameter binding infers these as services rather than the request body.
        builder.Services.AddSingleton(Mock.Of<IChatAvailability>());
        builder.Services.AddSingleton(Mock.Of<IAgentService>());
        builder.Services.AddSingleton(Mock.Of<ICurrentUserContext>());
        builder.Services.AddSingleton(Mock.Of<IChatHistoryRepository>());
        var app = builder.Build();
        app.MapGroup("/api").MapChatRoutes();
        return app;
    }

    private static RouteEndpoint Endpoint(WebApplication app, string pattern, string method) =>
        ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(x => x.Endpoints)
            .OfType<RouteEndpoint>()
            .Single(x => x.RoutePattern.RawText == pattern
                && x.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Contains(method));

    private static ServiceProvider Services(bool enabled, Mock<IAgentService> agent)
    {
        var availability = new Mock<IChatAvailability>();
        availability.Setup(x => x.IsEnabledAsync(It.IsAny<CancellationToken>())).ReturnsAsync(enabled);
        var user = new Mock<ICurrentUserContext>();
        user.SetupGet(x => x.UserId).Returns("user-1");
        return new ServiceCollection()
            .AddLogging()
            .AddProblemDetails()
            .AddSingleton(availability.Object)
            .AddSingleton(agent.Object)
            .AddSingleton(user.Object)
            .BuildServiceProvider();
    }

    [Fact]
    public void MapChatRoutes_When_Mapped_Then_StatusRequiresApiScopeAndChatHasTheFilter()
    {
        using var app = BuildApp();

        var status = Endpoint(app, "/api/chat/status", "GET");
        status.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(x => x.Policy).ShouldContain("ApiScope");

        // Filters are not metadata; prove the filter is on the chat endpoint by running it with chat off.
        var chat = Endpoint(app, "/api/chat", "POST");
        var agent = new Mock<IAgentService>();
        var context = new DefaultHttpContext { RequestServices = Services(false, agent) };
        context.Request.Method = "POST";
        context.Request.ContentType = "application/json";
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes("{\"content\":\"hi\"}"));
        context.Response.Body = new MemoryStream();

        chat.RequestDelegate!(context).GetAwaiter().GetResult();

        context.Response.StatusCode.ShouldBe(StatusCodes.Status503ServiceUnavailable);
        agent.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GetChatStatus_When_Called_Then_ReturnsSyncedValue()
    {
        using var app = BuildApp();
        var status = Endpoint(app, "/api/chat/status", "GET");
        var context = new DefaultHttpContext { RequestServices = Services(false, new Mock<IAgentService>()) };
        context.Response.Body = new MemoryStream();

        await status.RequestDelegate!(context);

        context.Response.Body.Position = 0;
        var body = await JsonSerializer.DeserializeAsync<ResultModel<ChatStatusDto>>(
            context.Response.Body, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        body!.IsError.ShouldBeFalse();
        body.Data!.Enabled.ShouldBeFalse();
    }
}
