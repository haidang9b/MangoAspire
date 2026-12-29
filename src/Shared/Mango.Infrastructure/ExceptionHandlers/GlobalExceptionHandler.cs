using Mango.Core.Domain;
using Mango.Core.Exceptions;
using Mango.Core.Extensions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Diagnostics;

namespace Mango.Infrastructure.ExceptionHandlers;

public class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger, IHostEnvironment environment) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken
    )
    {
        logger.LogError(
            exception, "Exception occurred: {Message}", exception.Message);
        var activity = Activity.Current;

        activity?.SetExceptionTags(exception);

        if (exception is ForbiddenException forbiddenException)
        {
            var apiResult = new ResultModel<string>(string.Empty, true, forbiddenException.Message);

            httpContext.Response.StatusCode = StatusCodes.Status403Forbidden;

            await httpContext.Response
                    .WriteAsJsonAsync(apiResult, cancellationToken);

            return true;
        }

        if (exception is DataVerificationException ex)
        {
            var apiResult = new ResultModel<string>(string.Empty, true, ex.Message);

            httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;

            await httpContext.Response
                    .WriteAsJsonAsync(apiResult, cancellationToken);

            return true;
        }

        if (exception is BadHttpRequestException badHttpRequestException)
        {
            httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
            var apiResult = new ResultModel<string>(string.Empty, true, badHttpRequestException.Message);

            await httpContext.Response
                    .WriteAsJsonAsync(apiResult, cancellationToken);

            return true;
        }

        // An unexpected exception's message can name a database host, port or query, so clients see
        // it only in Development. The trace id finds the full error in the logs.
        var data = new ProblemDetails
        {
            Detail = environment.IsDevelopment() ? exception.Message : "An unexpected error occurred.",
            Status = StatusCodes.Status500InternalServerError,
            Title = "Something went wrong"
        };
        data.Extensions["traceId"] = activity?.Id ?? httpContext.TraceIdentifier;

        httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await httpContext.Response
                .WriteAsJsonAsync(data, cancellationToken);

        return true;
    }
}
