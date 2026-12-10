using System.Text.Json;
using Mango.Core.Exceptions;
using Mango.Infrastructure.ExceptionHandlers;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;

namespace Mango.Infrastructure.Tests.ExceptionHandlers;

/// <summary>
/// BUGHUNT-001: an unhandled exception's message can carry Npgsql text or an internal host:port, so
/// a 500 shows it only in Development. Business errors keep their message everywhere.
/// </summary>
public class GlobalExceptionHandlerTests
{
    private const string InternalMessage = "Failed to connect to 10.0.0.5:5432 (Host=orderdb)";

    [Fact]
    public async Task TryHandleAsync_When_UnhandledExceptionInProduction_Then_HidesExceptionMessage()
    {
        // Arrange
        var handler = CreateHandler(Environments.Production);
        var context = CreateContext();

        // Act
        await handler.TryHandleAsync(context, new InvalidOperationException(InternalMessage), CancellationToken.None);

        // Assert
        context.Response.StatusCode.ShouldBe(StatusCodes.Status500InternalServerError);
        var body = ReadBody(context);
        body.GetProperty("title").GetString().ShouldBe("Something went wrong");
        body.GetProperty("detail").GetString().ShouldBe("An unexpected error occurred.");
        body.GetRawText().ShouldNotContain("5432");
        body.GetProperty("traceId").GetString().ShouldBe(context.TraceIdentifier);
    }

    [Fact]
    public async Task TryHandleAsync_When_UnhandledExceptionInDevelopment_Then_IncludesExceptionMessage()
    {
        // Arrange
        var handler = CreateHandler(Environments.Development);
        var context = CreateContext();

        // Act
        await handler.TryHandleAsync(context, new InvalidOperationException(InternalMessage), CancellationToken.None);

        // Assert
        context.Response.StatusCode.ShouldBe(StatusCodes.Status500InternalServerError);
        ReadBody(context).GetProperty("detail").GetString().ShouldBe(InternalMessage);
    }

    [Fact]
    public async Task TryHandleAsync_When_DataVerificationExceptionInProduction_Then_KeepsItsMessage()
    {
        // Arrange
        var handler = CreateHandler(Environments.Production);
        var context = CreateContext();

        // Act
        await handler.TryHandleAsync(context, new DataVerificationException("Coupon has expired."), CancellationToken.None);

        // Assert
        context.Response.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        ReadBody(context).GetRawText().ShouldContain("Coupon has expired.");
    }

    private static GlobalExceptionHandler CreateHandler(string environmentName)
    {
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(x => x.EnvironmentName).Returns(environmentName);

        return new GlobalExceptionHandler(NullLogger<GlobalExceptionHandler>.Instance, environment.Object);
    }

    private static DefaultHttpContext CreateContext() => new() { Response = { Body = new MemoryStream() } };

    private static JsonElement ReadBody(HttpContext context)
    {
        context.Response.Body.Position = 0;
        using var document = JsonDocument.Parse(context.Response.Body);
        return document.RootElement.Clone();
    }
}
