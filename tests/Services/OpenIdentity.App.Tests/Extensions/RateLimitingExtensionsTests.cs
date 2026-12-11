using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenIdentity.App.Controllers;
using OpenIdentity.App.Extensions;
using OpenIdentity.App.Models;
using Shouldly;
using System.Net;
using System.Reflection;

namespace OpenIdentity.App.Tests.Extensions;

/// <summary>
/// SEC-CRED-001: the login and register forms accepted unlimited posts, so passwords could be
/// guessed and accounts created as fast as a client could send.
/// </summary>
public class RateLimitingExtensionsTests
{
    private static readonly IPAddress ClientA = IPAddress.Parse("203.0.113.10");
    private static readonly IPAddress ClientB = IPAddress.Parse("203.0.113.20");

    [Fact]
    public async Task AddOpenIdentityServices_When_OneIpSendsMoreThanTenAccountPosts_Then_TheEleventhGets429()
    {
        // Arrange
        var builder = CreateBuilder();
        builder.AddOpenIdentityServices();
        using var services = builder.Services.BuildServiceProvider();

        var app = new ApplicationBuilder(services);
        app.UseRateLimiter();
        app.Run(context =>
        {
            context.Response.StatusCode = StatusCodes.Status200OK;
            return Task.CompletedTask;
        });
        var pipeline = app.Build();
        var endpoint = new Endpoint(
            _ => Task.CompletedTask,
            new EndpointMetadataCollection(new EnableRateLimitingAttribute(RateLimitingExtensions.AccountPolicyName)),
            "account-test");

        // Act
        List<int> fromA = [];
        for (var i = 0; i < 11; i++)
        {
            fromA.Add(await SendAsync(pipeline, services, endpoint, ClientA));
        }

        var fromB = await SendAsync(pipeline, services, endpoint, ClientB);

        // Assert
        fromA.Take(10).ShouldAllBe(status => status == StatusCodes.Status200OK);
        fromA[10].ShouldBe(StatusCodes.Status429TooManyRequests);
        fromB.ShouldBe(StatusCodes.Status200OK);
    }

    [Fact]
    public async Task UseOpenIdentityPipeline_When_OneIpPostsTheLoginFormElevenTimes_Then_TheEleventhGets429()
    {
        // Arrange - the service's own registrations and pipeline, run in process with no server and
        // no database. Ephemeral keys stand in for the development certificates Production skips.
        var builder = CreateBuilder();
        builder.AddOpenIdentityServices();
        builder.Services.AddOpenIddict().AddServer(options => options.AddEphemeralEncryptionKey().AddEphemeralSigningKey());
        await using var app = builder.Build();
        app.UseOpenIdentityPipeline();
        // What the host appends after a WebApplication's own middleware: run the selected endpoint.
        app.UseEndpoints(_ => { });
        var pipeline = ((IApplicationBuilder)app).Build();

        // Act
        List<int> statuses = [];
        for (var i = 0; i < 11; i++)
        {
            statuses.Add(await PostAsync(pipeline, app.Services, "/Account/Login", ClientA));
        }

        // Assert - the first ten reach MVC, which rejects the missing antiforgery token before the
        // controller (and so the database) is touched; the eleventh never gets that far.
        statuses.Take(10).ShouldAllBe(status => status == StatusCodes.Status400BadRequest);
        statuses[10].ShouldBe(StatusCodes.Status429TooManyRequests);
    }

    [Theory]
    [InlineData(nameof(AccountController.Login), typeof(LoginViewModel))]
    [InlineData(nameof(AccountController.Register), typeof(RegisterViewModel))]
    public void LoginAndRegister_When_Posted_Then_UseTheAccountPolicy(string action, Type model)
    {
        // Arrange
        var method = typeof(AccountController).GetMethod(action, [model])!;

        // Act
        var policy = method.GetCustomAttribute<EnableRateLimitingAttribute>()?.PolicyName;

        // Assert
        method.GetCustomAttribute<HttpPostAttribute>().ShouldNotBeNull();
        policy.ShouldBe(RateLimitingExtensions.AccountPolicyName);
    }

    /// <summary>
    /// Production, so no development certificate is created; nothing connects. Named after the
    /// service, as WebApplicationFactory does, so MVC finds its controllers.
    /// </summary>
    private static WebApplicationBuilder CreateBuilder()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production,
            ApplicationName = typeof(AccountController).Assembly.GetName().Name,
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:openidentitydb"] = "Host=localhost;Database=openidentitydb",
        });
        return builder;
    }

    private static async Task<int> PostAsync(RequestDelegate pipeline, IServiceProvider services, string path, IPAddress remoteIp)
    {
        await using var scope = services.CreateAsyncScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.Method = HttpMethods.Post;
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("localhost");
        context.Request.Path = path;
        context.Connection.RemoteIpAddress = remoteIp;
        context.Response.Body = new MemoryStream();

        await pipeline(context);
        return context.Response.StatusCode;
    }

    private static async Task<int> SendAsync(RequestDelegate pipeline, IServiceProvider services, Endpoint endpoint, IPAddress remoteIp)
    {
        var context = new DefaultHttpContext { RequestServices = services };
        context.Connection.RemoteIpAddress = remoteIp;
        context.Response.Body = new MemoryStream();
        context.SetEndpoint(endpoint);

        await pipeline(context);
        return context.Response.StatusCode;
    }
}
