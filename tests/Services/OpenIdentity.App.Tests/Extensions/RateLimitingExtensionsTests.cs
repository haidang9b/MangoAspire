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
        // Arrange - Production, so no development certificate is created; nothing connects.
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:openidentitydb"] = "Host=localhost;Database=openidentitydb",
        });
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

    [Theory]
    [InlineData(nameof(AccountController.Login), typeof(LoginViewModel))]
    [InlineData(nameof(AccountController.Register), typeof(RegisterViewModel))]
    public void AccountController_When_TheFormIsPosted_Then_TheAccountPolicyApplies(string action, Type model)
    {
        // Arrange
        var method = typeof(AccountController).GetMethod(action, [model])!;

        // Act
        var policy = method.GetCustomAttribute<EnableRateLimitingAttribute>()?.PolicyName;

        // Assert
        method.GetCustomAttribute<HttpPostAttribute>().ShouldNotBeNull();
        policy.ShouldBe(RateLimitingExtensions.AccountPolicyName);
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
