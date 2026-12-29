using FluentValidation;
using Mango.Core.Domain;
using Mango.Core.Exceptions;
using Mango.Infrastructure.ExceptionHandlers;
using Mango.Infrastructure.Extensions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;

namespace Mango.Infrastructure.Tests.Extensions;

/// <summary>
/// REFACTOR-VALIDATION-001: validation failures are results now, and the 400 that clients read must
/// stay exactly what <c>GlobalExceptionHandler</c> used to write for them.
/// </summary>
public class ResultModelExtensionsTests
{
    [Fact]
    public async Task ToHttpResult_When_RequestWasInvalid_Then_Answers400WithTheBodyClientsAlreadyRead()
    {
        // Arrange
        var result = ResultModel<Guid>.Invalid("Name is required.");

        // Act
        var (status, body) = await ExecuteAsync(result.ToHttpResult());

        // Assert
        status.ShouldBe(StatusCodes.Status400BadRequest);
        body.ShouldBe("""{"data":"","isError":true,"errorMessage":"Name is required."}""");
    }

    [Fact]
    public async Task ToHttpResult_When_RequestWasInvalid_Then_AnswersAsTheExceptionHandlerDoesForABusinessError()
    {
        // Arrange - quotes and markup, which a different JSON encoder would write differently.
        const string message = "'Code' must not contain <b> & \"quotes\".";
        var (handlerContext, services) = CreateContext();
        await using var _ = services;
        var handler = new GlobalExceptionHandler(NullLogger<GlobalExceptionHandler>.Instance, Mock.Of<IHostEnvironment>());
        await handler.TryHandleAsync(handlerContext, new DataVerificationException(message), CancellationToken.None);

        // Act
        var (resultContext, resultServices) = CreateContext();
        await using var __ = resultServices;
        await ResultModel<Guid>.Invalid(message).ToHttpResult().ExecuteAsync(resultContext);

        // Assert
        resultContext.Response.StatusCode.ShouldBe(handlerContext.Response.StatusCode);
        resultContext.Response.ContentType.ShouldBe(handlerContext.Response.ContentType);
        (await ReadBodyAsync(resultContext)).ShouldBe(await ReadBodyAsync(handlerContext));
    }

    [Fact]
    public async Task ToHttpResult_When_HandlerReturnedAnError_Then_Answers400()
    {
        // Arrange - never a 200 that says isError.
        var result = ResultModel<bool>.Create(false, true, "Order not found");

        // Act
        var (status, body) = await ExecuteAsync(result.ToHttpResult());

        // Assert
        status.ShouldBe(StatusCodes.Status400BadRequest);
        body.ShouldBe("""{"data":"","isError":true,"errorMessage":"Order not found"}""");
    }

    [Fact]
    public async Task ToHttpResult_When_Successful_Then_Answers200WithTheUnchangedBody()
    {
        // Arrange
        var result = ResultModel<bool>.Create(true);

        // Act
        var (status, body) = await ExecuteAsync(result.ToHttpResult());

        // Assert - IsValidationError is for our own code and stays out of the contract.
        status.ShouldBe(StatusCodes.Status200OK);
        body.ShouldBe("""{"data":true,"isError":false,"errorMessage":null}""");
    }

    [Fact]
    public async Task ToHttpResult_When_SuccessfulWithItsOwnResponse_Then_ReturnsThatResponse()
    {
        // Arrange
        var result = ResultModel<bool>.Create(true);

        // Act
        var (status, _) = await ExecuteAsync(result.ToHttpResult(() => Results.Created("/api/things/1", result)));

        // Assert
        status.ShouldBe(StatusCodes.Status201Created);
    }

    [Fact]
    public async Task ToHttpResult_When_RequestWasInvalid_Then_NeverBuildsTheSuccessResponse()
    {
        // Arrange - the success response may read input that failed validation, such as a null code.
        var result = ResultModel<Guid>.Invalid("Code is required.");

        // Act
        var (status, _) = await ExecuteAsync(
            result.ToHttpResult(() => throw new InvalidOperationException("built from invalid input")));

        // Assert
        status.ShouldBe(StatusCodes.Status400BadRequest);
    }

    [Fact]
    public void ThrowIfInvalid_When_RequestWasInvalid_Then_ThrowsTheValidationError()
    {
        // Arrange - the event bus dead-letters a message only when its handler throws.
        var result = ResultModel<bool>.Invalid("Correlation id is required.");

        // Act
        var act = () => result.ThrowIfInvalid();

        // Assert
        act.ShouldThrow<ValidationException>().Message.ShouldBe("Correlation id is required.");
    }

    [Fact]
    public void ThrowIfInvalid_When_HandlerReturnedAnError_Then_DoesNotThrow()
    {
        // Arrange - a saga step's own failure has already told the saga, so its message is acked.
        var result = ResultModel<bool>.Create(false, true, "Payment declined");

        // Act
        var act = () => result.ThrowIfInvalid();

        // Assert
        act.ShouldNotThrow();
    }

    [Fact]
    public void ThrowIfInvalid_When_Successful_Then_DoesNotThrow()
    {
        // Arrange
        var result = ResultModel<bool>.Create(true);

        // Act
        var act = () => result.ThrowIfInvalid();

        // Assert
        act.ShouldNotThrow();
    }

    private static async Task<(int Status, string Body)> ExecuteAsync(IResult result)
    {
        var (context, services) = CreateContext();
        await using var _ = services;

        await result.ExecuteAsync(context);

        return (context.Response.StatusCode, await ReadBodyAsync(context));
    }

    private static (DefaultHttpContext Context, ServiceProvider Services) CreateContext()
    {
        var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Response.Body = new MemoryStream();
        return (context, services);
    }

    private static async Task<string> ReadBodyAsync(HttpContext context)
    {
        context.Response.Body.Position = 0;
        return await new StreamReader(context.Response.Body).ReadToEndAsync();
    }
}
