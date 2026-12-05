using System.Security.Cryptography;
using Mango.Infrastructure.Extensions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Mango.Infrastructure.Tests.Auth;

/// <summary>
/// Sends a request through the real <c>AddMangoJwtAuthentication()</c> registration and the real
/// authentication and authorization middleware, and returns the status a client would see. A static
/// signing key and issuer stand in for the identity provider's discovery document, so tokens can be
/// minted with any <c>aud</c> and <c>scope</c>. Orders.API.Tests compiles this file too (a linked
/// item), to run its real route metadata through the same pipeline.
/// </summary>
internal static class JwtTestPipeline
{
    public const string Issuer = "https://identity.test";

    private static readonly RsaSecurityKey SigningKey = new(RSA.Create(2048)) { KeyId = "test-signing-key" };

    /// <summary>A signed access token. <paramref name="audiences"/> empty means no <c>aud</c> claim.</summary>
    public static string CreateToken(IReadOnlyCollection<string> audiences, string? scope = "openid profile mango")
    {
        var claims = new Dictionary<string, object> { ["sub"] = "c2222222-2222-2222-2222-222222222222" };
        if (scope is not null)
        {
            claims["scope"] = scope;
        }

        if (audiences.Count == 1)
        {
            claims["aud"] = audiences.Single();
        }
        else if (audiences.Count > 1)
        {
            claims["aud"] = audiences.ToArray();
        }

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Claims = claims,
            Expires = DateTime.UtcNow.AddMinutes(5),
            SigningCredentials = new SigningCredentials(SigningKey, SecurityAlgorithms.RsaSha256)
        });
    }

    /// <summary>An endpoint carrying only the given route metadata, such as an authorize attribute.</summary>
    public static Endpoint Endpoint(params object[] metadata) =>
        new(_ => Task.CompletedTask, new EndpointMetadataCollection(metadata), "test endpoint");

    /// <summary>
    /// Runs <paramref name="endpoint"/>'s authorization for an API registered with
    /// <paramref name="audience"/>, with <paramref name="token"/> as the bearer token (none when null).
    /// </summary>
    public static async Task<int> SendAsync(string audience, Endpoint endpoint, string? token)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ServiceUrls:IdentityApp"] = Issuer })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        // The authorization middleware's policy cache reads the endpoint data sources.
        services.AddRouting();
        services.AddMangoJwtAuthentication(configuration, audience);
        // Runs before JwtBearer's post-configuration, which then uses this static document instead
        // of fetching the provider's discovery endpoint.
        services.Configure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
        {
            var document = new OpenIdConnectConfiguration { Issuer = Issuer };
            document.SigningKeys.Add(SigningKey);
            options.Configuration = document;
        });

        await using var provider = services.BuildServiceProvider();

        var app = new ApplicationBuilder(provider);
        app.UseAuthentication();
        app.UseAuthorization();
        app.Run(context =>
        {
            context.Response.StatusCode = StatusCodes.Status200OK;
            return Task.CompletedTask;
        });
        var pipeline = app.Build();

        var context = new DefaultHttpContext { RequestServices = provider };
        context.SetEndpoint(endpoint);
        if (token is not null)
        {
            context.Request.Headers.Authorization = $"Bearer {token}";
        }

        await pipeline(context);

        return context.Response.StatusCode;
    }
}
