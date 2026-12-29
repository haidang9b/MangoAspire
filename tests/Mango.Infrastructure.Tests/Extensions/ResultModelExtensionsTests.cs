using FluentValidation;
using Mango.Core.Domain;
using Mango.Core.Exceptions;
using Mango.Infrastructure.ExceptionHandlers;
using Mango.Infrastructure.Extensions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;

namespace Mango.Infrastructure.Tests.Extensions;

/// <summary>
/// REFACTOR-VALIDATION-001: validation failures are results now. The 400 keeps the members that
/// <c>GlobalExceptionHandler</c> used to write and adds <c>validationErrors</c>; business errors and
/// successes keep their exact bodies.
/// </summary>
public class ResultModelExtensionsTests
{
    [Fact]
    public async Task ToHttpResult_When_RequestWasInvalid_Then_Answers400WithEveryError()
    {
        // Arrange
        var result = ResultModel<Guid>.Invalid(
        [
            new ValidationError("Name", "NotEmptyValidator", "Name is required."),
            new ValidationError("UnitPrice", "GreaterThanValidator", "Price is too low.")
        ]);

        // Act
        var (status, body) = await ExecuteAsync(result.ToHttpResult());

        // Assert
        status.ShouldBe(StatusCodes.Status400BadRequest);
        body.ShouldBe(
            """{"data":"","isError":true,"errorMessage":"Name is required.","validationErrors":[""" +
            """{"field":"name","message":"Name is required."},{"field":"unitPrice","message":"Price is too low."}]}""");
    }

    [Fact]
    public async Task ToHttpResult_When_HandlerReturnedAnError_Then_AnswersAsTheExceptionHandlerDoes()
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
        await ResultModel<Guid>.Create(default, true, message).ToHttpResult().ExecuteAsync(resultContext);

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

    [Theory]
    [InlineData("Lines[1].Quantity", null, "lines[1].quantity")]
    [InlineData("Cart.Count", null, "cart.count")]
    [InlineData("Cart.Count", "Cart", "count")]
    [InlineData("Cart.Lines[1].ProductId", "Cart", "lines[1].productId")]
    [InlineData("CartId", "Cart", "cartId")]
    public async Task ToHttpResult_When_AFieldIsNested_Then_NamesThePathTheClientSent(string property, string? bodyProperty, string field)
    {
        // Arrange - a route that wraps the request body in its command names the wrapping property.
        var result = ResultModel<bool>.Invalid([new ValidationError(property, "NotEmptyValidator", "Required.")]);

        // Act
        var (_, body) = await ExecuteAsync(result.ToHttpResult(bodyProperty: bodyProperty));

        // Assert
        body.ShouldContain($$"""
            "validationErrors":[{"field":"{{field}}","message":"Required."}]
            """, Case.Sensitive);
    }

    [Fact]
    public async Task ToHttpResult_When_Successful_Then_Answers200WithTheUnchangedBody()
    {
        // Arrange
        var result = ResultModel<bool>.Create(true);

        // Act
        var (status, body) = await ExecuteAsync(result.ToHttpResult());

        // Assert - ValidationErrors stays out of a body that has none.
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
        var result = ResultModel<Guid>.Invalid([new ValidationError("Code", "NotEmptyValidator", "Code is required.")]);

        // Act
        var (status, _) = await ExecuteAsync(
            result.ToHttpResult(() => throw new InvalidOperationException("built from invalid input")));

        // Assert
        status.ShouldBe(StatusCodes.Status400BadRequest);
    }

    [Fact]
    public void ThrowIfInvalid_When_RequestWasInvalid_Then_ThrowsEveryFieldAndRuleButNoMessage()
    {
        // Arrange - the event bus dead-letters a message only when its handler throws, and writes the
        // exception's text to logs, spans and dead-letter headers.
        var result = ResultModel<bool>.Invalid(
        [
            new ValidationError("CorrelationId", "NotEmptyValidator", "Correlation id is required."),
            new ValidationError("Items[0].Quantity", "InclusiveBetweenValidator", "You entered 7777.")
        ]);

        // Act
        var act = () => result.ThrowIfInvalid();

        // Assert
        act.ShouldThrow<ValidationException>().ToString()
            .ShouldContain("CorrelationId: NotEmptyValidator, Items[0].Quantity: InclusiveBetweenValidator");
        act.ShouldThrow<ValidationException>().ToString().ShouldNotContain("You entered 7777.");
        act.ShouldThrow<ValidationException>().ToString().ShouldNotContain("Correlation id is required.");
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
