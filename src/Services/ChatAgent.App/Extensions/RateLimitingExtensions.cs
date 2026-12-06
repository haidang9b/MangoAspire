using Microsoft.AspNetCore.RateLimiting;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.RateLimiting;

namespace ChatAgent.App.Extensions;

/// <summary>
/// Throttling for the chat endpoint.
/// </summary>
public static class RateLimitingExtensions
{
    /// <summary>
    /// The chat turn policy: a sliding window of turns per customer, plus a bound on how many of
    /// that customer's turns may be in flight at once.
    /// </summary>
    /// <remarks>
    /// One policy name, because an endpoint gets one. The rate limiter middleware reads a single
    /// <see cref="EnableRateLimitingAttribute"/> (the last one added), so a second
    /// <c>RequireRateLimiting</c> on the route silently replaced the first and the window never
    /// applied. The in-flight bound therefore lives on the global limiter, scoped to endpoints that
    /// carry this policy.
    /// </remarks>
    public const string ChatPolicyName = "chat";

    public static IServiceCollection AddChatRateLimiting(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var options = configuration
            .GetSection(AIAgentConfiguration.SectionName)
            .GetSection(nameof(AIAgentConfiguration.RateLimit))
            .Get<RateLimitOptions>() ?? new RateLimitOptions();

        services.AddRateLimiter(limiter =>
        {
            limiter.AddPolicy(ChatPolicyName, httpContext =>
            {
                // Registered even when disabled: RequireRateLimiting on the endpoint fails at
                // startup against a policy that does not exist, so switching this off in
                // configuration must not turn into a service that will not boot.
                if (!options.Enabled)
                {
                    return RateLimitPartition.GetNoLimiter("disabled");
                }

                return RateLimitPartition.GetSlidingWindowLimiter(
                    ResolvePartitionKey(httpContext),
                    _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = options.PermitLimit,
                        Window = TimeSpan.FromSeconds(options.WindowSeconds),
                        SegmentsPerWindow = options.SegmentsPerWindow,
                        // Never queue: a queued turn holds the connection open while it waits,
                        // which is the resource the limit exists to protect.
                        QueueLimit = 0,
                    });
            });

            // The turn is buffered end to end before anything streams, so it occupies a
            // connection and an agent slot for tens of seconds. Without a concurrency bound, one
            // customer with several tabs open monopolises the service while staying comfortably
            // inside the per-minute allowance above.
            //
            // Global rather than a second policy (see ChatPolicyName). The middleware acquires the
            // global lease first and releases it if the endpoint policy then rejects, so a turn
            // refused for concurrency never spends a window permit. A chained limiter per
            // partition was the alternative, but RateLimiter.CreateChained does not dispose the
            // limiters it wraps, which would leak every sliding window's replenishment timer.
            limiter.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
            {
                if (!options.Enabled || !IsChatTurn(httpContext))
                {
                    return RateLimitPartition.GetNoLimiter(string.Empty);
                }

                return RateLimitPartition.GetConcurrencyLimiter(
                    ResolvePartitionKey(httpContext),
                    _ => new ConcurrencyLimiterOptions
                    {
                        PermitLimit = options.ConcurrentTurns,
                        QueueLimit = 0,
                    });
            });

            limiter.OnRejected = async (context, cancellationToken) =>
            {
                context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                context.HttpContext.Response.Headers.RetryAfter = options.RetryAfterSeconds.ToString();
                context.HttpContext.Response.ContentType = "application/json";

                var logger = context.HttpContext.RequestServices
                    .GetRequiredService<ILoggerFactory>()
                    .CreateLogger(typeof(RateLimitingExtensions));

                logger.LogWarning(
                    "Chat rate limit rejected a request from {Partition}.", ResolvePartitionKey(context.HttpContext));

                // Deliberately not ResultModel<T>. The SPA reads `message` off the error body
                // (src/UI/mango-ui/src/api/chat.ts), whereas ResultModel serialises `errorMessage`
                // — so the repo-conventional shape would surface as "Failed to send message" and
                // hide the actual reason from the customer.
                await context.HttpContext.Response.WriteAsync(
                    JsonSerializer.Serialize(new
                    {
                        message = options.RejectionMessage,
                        retryAfterSeconds = options.RetryAfterSeconds,
                    }),
                    cancellationToken);
            };
        });

        return services;
    }

    private static bool IsChatTurn(HttpContext httpContext)
        => httpContext.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName
            == ChatPolicyName;

    /// <summary>
    /// Partitions by customer, falling back to the connection for a principal with no subject.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Reads the claim straight off <c>HttpContext.User</c> rather than through
    /// <c>ICurrentUserContext</c>: the rate limiter middleware runs before
    /// <c>UseCurrentUserContext</c>, so the context object is not populated yet.
    /// </para>
    /// <para>
    /// <see cref="ClaimTypes.NameIdentifier"/> first, the claim <c>CurrentUserContextMiddleware</c>
    /// reads. JwtBearer maps the token's <c>sub</c> onto it by default, so a lookup of
    /// <c>"sub"</c> found nothing and every customer fell through to the gateway's IP - one bucket
    /// for everyone. The raw <c>sub</c> is kept as a second choice for a scheme that turns
    /// mapping off. The prefixes keep a subject-less caller's IP bucket apart from every customer's.
    /// </para>
    /// </remarks>
    private static string ResolvePartitionKey(HttpContext httpContext)
    {
        var subject = httpContext.User.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? httpContext.User.FindFirst("sub")?.Value;

        if (!string.IsNullOrEmpty(subject))
        {
            return $"user:{subject}";
        }

        var remoteIp = httpContext.Connection.RemoteIpAddress?.ToString();
        return remoteIp is null ? "anonymous" : $"ip:{remoteIp}";
    }
}
