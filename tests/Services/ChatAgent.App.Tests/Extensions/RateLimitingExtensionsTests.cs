using ChatAgent.App.Extensions;
using ChatAgent.App.Routes;
using ChatAgent.App.Services.Interfaces;
using Mango.Core.Auth;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Moq;
using Shouldly;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;

namespace ChatAgent.App.Tests.Extensions;

/// <summary>
/// Pins who shares a chat rate-limit bucket, and that both chat limits actually apply.
/// </summary>
/// <remarks>
/// Every request reaches ChatAgent through the gateway, so <c>RemoteIpAddress</c> is the
/// gateway's address for every customer. A partition key that falls back to the IP therefore puts
/// every customer in one bucket, and one customer can throttle chat for everyone. The principals
/// here come from the token handler JwtBearer uses by default, so the claim types are the ones the
/// real middleware produces, not the ones a hand-built identity would guess at.
/// </remarks>
public class RateLimitingExtensionsTests
{
    private const string Issuer = "https://identity.test";

    private static readonly IPAddress GatewayIp = IPAddress.Parse("10.0.0.5");

    private static readonly SymmetricSecurityKey SigningKey = new(RandomNumberGenerator.GetBytes(32));

    private static readonly RequestDelegate Ok = context =>
    {
        context.Response.StatusCode = StatusCodes.Status200OK;
        return Task.CompletedTask;
    };

    /// <summary>
    /// Validates a signed access token with the handler JwtBearer installs by default and
    /// returns the principal it builds, exactly as <c>JwtBearerHandler</c> would.
    /// </summary>
    /// <param name="subject">The token's <c>sub</c>; null for a client-credentials token.</param>
    private static async Task<ClaimsPrincipal> CreateJwtBearerPrincipalAsync(string? subject)
    {
        var bearerOptions = new JwtBearerOptions();

        var claims = new Dictionary<string, object>
        {
            ["client_id"] = "mango-spa",
            ["scope"] = "mango",
        };

        if (subject is not null)
        {
            claims[JwtRegisteredClaimNames.Sub] = subject;
        }

        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Expires = DateTime.UtcNow.AddMinutes(5),
            Claims = claims,
            SigningCredentials = new SigningCredentials(SigningKey, SecurityAlgorithms.HmacSha256),
        });

        var result = await bearerOptions.TokenHandlers.Single().ValidateTokenAsync(
            token,
            new TokenValidationParameters
            {
                ValidIssuer = Issuer,
                ValidateAudience = false,
                IssuerSigningKey = SigningKey,
            });

        result.IsValid.ShouldBeTrue(result.Exception?.Message);
        return new ClaimsPrincipal(result.ClaimsIdentity);
    }

    private static ServiceProvider BuildServices(int permitLimit, int concurrentTurns)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AIAgent:RateLimit:PermitLimit"] = permitLimit.ToString(),
                ["AIAgent:RateLimit:ConcurrentTurns"] = concurrentTurns.ToString(),
            })
            .Build();

        return new ServiceCollection()
            .AddLogging()
            .AddChatRateLimiting(configuration)
            .BuildServiceProvider();
    }

    /// <summary>
    /// The rate limiter middleware in front of a terminal handler, run without a server.
    /// </summary>
    private static RequestDelegate BuildPipeline(IServiceProvider services, RequestDelegate terminal)
    {
        var app = new ApplicationBuilder(services);
        app.UseRateLimiter();
        app.Run(terminal);
        return app.Build();
    }

    private static async Task<int> SendAsync(
        RequestDelegate pipeline,
        IServiceProvider services,
        Endpoint endpoint,
        ClaimsPrincipal user,
        IPAddress? remoteIp = null)
    {
        var context = new DefaultHttpContext
        {
            RequestServices = services,
            User = user,
        };

        context.Connection.RemoteIpAddress = remoteIp ?? GatewayIp;
        context.Response.Body = new MemoryStream();
        context.SetEndpoint(endpoint);

        await pipeline(context);
        return context.Response.StatusCode;
    }

    private static Endpoint ChatPolicyEndpoint()
        => new(
            _ => Task.CompletedTask,
            new EndpointMetadataCollection(new EnableRateLimitingAttribute(RateLimitingExtensions.ChatPolicyName)),
            "chat-test");

    /// <summary>
    /// A real chat endpoint (<c>ChatPrompt</c> is <c>POST /api/chat</c>, <c>GetChatHistory</c> is
    /// <c>GET /api/chat-histories</c>), built by <see cref="ChatRoute.MapChatRoutes"/> rather than
    /// restated here.
    /// </summary>
    private static Endpoint GetRealEndpoint(string endpointName)
    {
        var builder = WebApplication.CreateSlimBuilder();

        // Only so the route's handler parameters bind as services; nothing here is invoked.
        builder.Services.AddSingleton(Mock.Of<IAgentService>());
        builder.Services.AddSingleton(Mock.Of<IChatHistoryRepository>());
        builder.Services.AddSingleton(Mock.Of<ICurrentUserContext>());

        using var app = builder.Build();
        app.MapGroup("/api").MapChatRoutes();

        // Materialised before the app is disposed; only the metadata is used afterwards.
        return ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .Single(e => e.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName == endpointName);
    }

    private static Endpoint GetRealChatEndpoint() => GetRealEndpoint("ChatPrompt");

    [Fact]
    public async Task JwtBearerDefaults_When_TokenCarriesSub_Then_SubjectArrivesAsNameIdentifier()
    {
        // Arrange
        var bearerOptions = new JwtBearerOptions();

        // Act
        var principal = await CreateJwtBearerPrincipalAsync("user-a");

        // Assert
        // The premise of the partition key: nothing in ChatAgent turns inbound claim mapping off,
        // so "sub" is renamed and a FindFirst("sub") lookup finds nothing.
        bearerOptions.MapInboundClaims.ShouldBeTrue();
        principal.FindFirst(ClaimTypes.NameIdentifier)?.Value.ShouldBe("user-a");
        principal.FindFirst(JwtRegisteredClaimNames.Sub).ShouldBeNull();
    }

    [Fact]
    public async Task ChatPolicy_When_TwoUsersShareTheGatewayIp_Then_EachUserHasItsOwnWindow()
    {
        // Arrange
        using var services = BuildServices(permitLimit: 1, concurrentTurns: 5);
        var pipeline = BuildPipeline(services, Ok);
        var endpoint = ChatPolicyEndpoint();
        var userA = await CreateJwtBearerPrincipalAsync("user-a");
        var userB = await CreateJwtBearerPrincipalAsync("user-b");

        // Act
        var firstFromA = await SendAsync(pipeline, services, endpoint, userA);
        var firstFromB = await SendAsync(pipeline, services, endpoint, userB);
        var secondFromA = await SendAsync(pipeline, services, endpoint, userA);

        // Assert
        firstFromA.ShouldBe(StatusCodes.Status200OK);
        firstFromB.ShouldBe(StatusCodes.Status200OK);
        secondFromA.ShouldBe(StatusCodes.Status429TooManyRequests);
    }

    [Fact]
    public async Task ChatPolicy_When_AnotherUserHasATurnInFlight_Then_TheRequestIsNotRejected()
    {
        // Arrange
        using var services = BuildServices(permitLimit: 10, concurrentTurns: 1);
        var release = new TaskCompletionSource();
        var pipeline = BuildPipeline(services, async context =>
        {
            if (context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value == "user-a")
            {
                await release.Task;
            }

            context.Response.StatusCode = StatusCodes.Status200OK;
        });
        var endpoint = ChatPolicyEndpoint();
        var userA = await CreateJwtBearerPrincipalAsync("user-a");
        var userB = await CreateJwtBearerPrincipalAsync("user-b");

        // Act
        var inFlightFromA = SendAsync(pipeline, services, endpoint, userA);
        var fromB = await SendAsync(pipeline, services, endpoint, userB);
        var secondFromA = await SendAsync(pipeline, services, endpoint, userA);
        release.SetResult();
        var firstFromA = await inFlightFromA;

        // Assert
        fromB.ShouldBe(StatusCodes.Status200OK);
        secondFromA.ShouldBe(StatusCodes.Status429TooManyRequests);
        firstFromA.ShouldBe(StatusCodes.Status200OK);
    }

    [Fact]
    public async Task ChatPolicy_When_ATurnIsRejectedForConcurrency_Then_ItDoesNotSpendAWindowPermit()
    {
        // Arrange
        using var services = BuildServices(permitLimit: 2, concurrentTurns: 1);
        var release = new TaskCompletionSource();
        var holdNext = true;
        var pipeline = BuildPipeline(services, async context =>
        {
            if (holdNext)
            {
                holdNext = false;
                await release.Task;
            }

            context.Response.StatusCode = StatusCodes.Status200OK;
        });
        var endpoint = ChatPolicyEndpoint();
        var user = await CreateJwtBearerPrincipalAsync("user-a");

        // Act
        var inFlight = SendAsync(pipeline, services, endpoint, user);
        var overlapping = await SendAsync(pipeline, services, endpoint, user);
        release.SetResult();
        var first = await inFlight;
        var afterwards = await SendAsync(pipeline, services, endpoint, user);

        // Assert
        // The overlapping turn was refused by the in-flight bound before the window was asked, so
        // the second of the two window permits is still there for the next turn.
        first.ShouldBe(StatusCodes.Status200OK);
        overlapping.ShouldBe(StatusCodes.Status429TooManyRequests);
        afterwards.ShouldBe(StatusCodes.Status200OK);
    }

    [Fact]
    public async Task ChatPolicy_When_TheWindowRejects_Then_TheInFlightPermitIsReleased()
    {
        // Arrange
        using var services = BuildServices(permitLimit: 1, concurrentTurns: 1);
        var pipeline = BuildPipeline(services, Ok);
        var endpoint = ChatPolicyEndpoint();
        var user = await CreateJwtBearerPrincipalAsync("user-a");

        // Act
        var first = await SendAsync(pipeline, services, endpoint, user);
        var overWindow = await SendAsync(pipeline, services, endpoint, user);

        // Assert
        // The in-flight lease is taken before the window is asked; when the window refuses, the
        // lease must go back, or the customer would be locked out after the window reopens.
        first.ShouldBe(StatusCodes.Status200OK);
        overWindow.ShouldBe(StatusCodes.Status429TooManyRequests);

        var probe = new DefaultHttpContext { User = user };
        probe.Connection.RemoteIpAddress = GatewayIp;
        probe.SetEndpoint(endpoint);

        var globalLimiter = services.GetRequiredService<IOptions<RateLimiterOptions>>().Value.GlobalLimiter;
        globalLimiter.ShouldNotBeNull();
        globalLimiter.GetStatistics(probe)!.CurrentAvailablePermits.ShouldBe(1);
    }

    [Fact]
    public async Task GlobalLimiter_When_NonChatRequestsOverlap_Then_NoneIsRejected()
    {
        // Arrange
        // The in-flight bound is global so that it can sit beside the window; it must still apply
        // to chat turns only, not to the history read or anything else on the service.
        using var services = BuildServices(permitLimit: 1, concurrentTurns: 1);
        var release = new TaskCompletionSource();
        var holdNext = true;
        var pipeline = BuildPipeline(services, async context =>
        {
            if (holdNext)
            {
                holdNext = false;
                await release.Task;
            }

            context.Response.StatusCode = StatusCodes.Status200OK;
        });
        var historyRead = GetRealEndpoint("GetChatHistory");
        var user = await CreateJwtBearerPrincipalAsync("user-a");

        // Act
        var inFlight = SendAsync(pipeline, services, historyRead, user);
        var overlapping = await SendAsync(pipeline, services, historyRead, user);
        var another = await SendAsync(pipeline, services, historyRead, user);
        release.SetResult();
        var first = await inFlight;

        // Assert
        overlapping.ShouldBe(StatusCodes.Status200OK);
        another.ShouldBe(StatusCodes.Status200OK);
        first.ShouldBe(StatusCodes.Status200OK);
    }

    [Fact]
    public async Task ChatPolicy_When_PrincipalHasNoSubject_Then_PartitionsByClientIpApartFromCustomers()
    {
        // Arrange
        using var services = BuildServices(permitLimit: 1, concurrentTurns: 5);
        var pipeline = BuildPipeline(services, Ok);
        var endpoint = ChatPolicyEndpoint();
        var machine = await CreateJwtBearerPrincipalAsync(subject: null);
        var customer = await CreateJwtBearerPrincipalAsync("user-a");
        var otherIp = IPAddress.Parse("10.0.0.9");

        // Act
        var firstFromGatewayIp = await SendAsync(pipeline, services, endpoint, machine);
        var customerOnGatewayIp = await SendAsync(pipeline, services, endpoint, customer);
        var fromOtherIp = await SendAsync(pipeline, services, endpoint, machine, otherIp);
        var secondFromGatewayIp = await SendAsync(pipeline, services, endpoint, machine);

        // Assert
        firstFromGatewayIp.ShouldBe(StatusCodes.Status200OK);
        customerOnGatewayIp.ShouldBe(StatusCodes.Status200OK);
        fromOtherIp.ShouldBe(StatusCodes.Status200OK);
        secondFromGatewayIp.ShouldBe(StatusCodes.Status429TooManyRequests);
    }

    [Fact]
    public async Task ChatRoute_When_OneUserExceedsThePermitLimit_Then_TheWindowLimitIsEnforced()
    {
        // Arrange
        using var services = BuildServices(permitLimit: 2, concurrentTurns: 1);
        var pipeline = BuildPipeline(services, Ok);
        var endpoint = GetRealChatEndpoint();
        var user = await CreateJwtBearerPrincipalAsync("user-a");

        // Act
        var statuses = new List<int>();
        for (var i = 0; i < 3; i++)
        {
            statuses.Add(await SendAsync(pipeline, services, endpoint, user));
        }

        // Assert
        // Sequential turns never overlap, so only the window limit can reject the third.
        statuses.ShouldBe([StatusCodes.Status200OK, StatusCodes.Status200OK, StatusCodes.Status429TooManyRequests]);
    }

    [Fact]
    public void ChatRoute_When_Mapped_Then_RequiresTheApiScopePolicyAndOneRateLimitPolicy()
    {
        // Arrange
        var endpoint = GetRealChatEndpoint();

        // Act
        var authorization = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
        var rateLimiting = endpoint.Metadata.GetOrderedMetadata<EnableRateLimitingAttribute>();

        // Assert
        authorization.ShouldContain(a => a.Policy == "ApiScope");
        rateLimiting.Count.ShouldBe(1);
        rateLimiting[0].PolicyName.ShouldBe(RateLimitingExtensions.ChatPolicyName);
    }
}
