using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;

namespace OpenIdentity.App.Extensions;

/// <summary>
/// Throttles the login and register form posts (SEC-CRED-001), which otherwise let a client guess
/// passwords and create accounts as fast as it could send.
/// </summary>
public static class RateLimitingExtensions
{
    /// <summary>The policy on the Login and Register POST actions.</summary>
    public const string AccountPolicyName = "account";

    public static IServiceCollection AddAccountRateLimiting(this IServiceCollection services)
        => services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            // Per client IP: nobody is signed in yet. Browsers reach the identity provider directly,
            // not through the gateway, so the remote address is the client's own.
            limiter.AddPolicy(AccountPolicyName, httpContext => RateLimitPartition.GetFixedWindowLimiter(
                httpContext.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 10,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }));
        });
}
