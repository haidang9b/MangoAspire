using Mango.Infrastructure.ExceptionHandlers;
using Mango.Infrastructure.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Logging;

namespace Mango.Infrastructure.Tests.ExceptionHandlers;

/// <summary>
/// REFACTOR-CONFIG-001: routes now pass the request's token on, so a client that disconnects makes
/// the handler throw <see cref="OperationCanceledException"/>. The pipeline behind
/// <c>UseGlobalExceptionHandler</c> must answer that with 499 without logging a server error.
/// </summary>
public class AbortedRequestTests
{
    [Fact]
    public async Task UseGlobalExceptionHandler_When_TheClientDisconnected_Then_Answers499WithoutTheGlobalHandler()
    {
        // Arrange
        var logs = new List<LogEntry>();
        await using var app = BuildApp(logs);
        var pipeline = ((IApplicationBuilder)app).Build();
        var services = app.Services;
        using var aborted = new CancellationTokenSource();
        await aborted.CancelAsync();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Features.Set<IHttpRequestLifetimeFeature>(new HttpRequestLifetimeFeature { RequestAborted = aborted.Token });

        // Act
        await pipeline(context);

        // Assert
        context.Response.StatusCode.ShouldBe(StatusCodes.Status499ClientClosedRequest);
        logs.ShouldNotContain(entry => entry.Category == typeof(GlobalExceptionHandler).FullName && entry.Level == LogLevel.Error);
    }

    [Fact]
    public async Task UseGlobalExceptionHandler_When_ACancellationIsNotAClientDisconnect_Then_TheGlobalHandlerAnswers500()
    {
        // Arrange - e.g. an HTTP call timing out inside the handler.
        var logs = new List<LogEntry>();
        await using var app = BuildApp(logs);
        var pipeline = ((IApplicationBuilder)app).Build();
        var services = app.Services;
        var context = new DefaultHttpContext { RequestServices = services };

        // Act
        await pipeline(context);

        // Assert
        context.Response.StatusCode.ShouldBe(StatusCodes.Status500InternalServerError);
        logs.ShouldContain(entry => entry.Category == typeof(GlobalExceptionHandler).FullName && entry.Level == LogLevel.Error);
    }

    private static WebApplication BuildApp(List<LogEntry> logs)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(new ListLoggerProvider(logs));
        builder.Services.AddGlobalExceptionHandler();

        var app = builder.Build();
        app.UseGlobalExceptionHandler();
        app.Run(context => throw new OperationCanceledException(context.RequestAborted));

        return app;
    }

    private sealed record LogEntry(string Category, LogLevel Level);

    private sealed class ListLoggerProvider(List<LogEntry> logs) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new ListLogger(categoryName, logs);

        public void Dispose()
        {
        }

        private sealed class ListLogger(string category, List<LogEntry> logs) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                lock (logs)
                {
                    logs.Add(new LogEntry(category, logLevel));
                }
            }
        }
    }
}
