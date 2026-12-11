using ChatAgent.App.Services.Interfaces;

namespace ChatAgent.App.Routes;

/// <summary>
/// Refuses a chat send with a 503 while an administrator has chat turned off. Runs after the rate
/// limiter, so a refused send still uses a permit.
/// </summary>
public class ChatAvailabilityFilter(IChatAvailability availability) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        if (!await availability.IsEnabledAsync(context.HttpContext.RequestAborted))
        {
            return Results.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Chat is turned off",
                detail: "An administrator has turned chat with the assistant off.",
                extensions: new Dictionary<string, object?> { ["code"] = "chat_disabled" });
        }

        return await next(context);
    }
}
