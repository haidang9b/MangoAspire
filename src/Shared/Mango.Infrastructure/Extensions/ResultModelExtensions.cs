using FluentValidation;
using Mango.Core.Domain;
using Microsoft.AspNetCore.Http;
using System.Text.Json;

namespace Mango.Infrastructure.Extensions;

public static class ResultModelExtensions
{
    extension<T>(ResultModel<T> result) where T : notnull
    {
        /// <summary>
        /// The response for a request that a route sent: 400 when it failed, else
        /// <paramref name="onSuccess"/>, or 200 with the result.
        /// </summary>
        /// <param name="onSuccess">A delegate because it may read input that failed validation.</param>
        /// <param name="bodyProperty">
        /// The property of the command that holds the request body, when the route wraps it. It is left
        /// out of the field names, because the client never sent it.
        /// </param>
        public IResult ToHttpResult(Func<IResult>? onSuccess = null, string? bodyProperty = null)
        {
            if (result.ValidationErrors.Count > 0)
            {
                return Results.BadRequest(new InvalidRequestBody(string.Empty, true, result.ErrorMessage,
                    [.. result.ValidationErrors.Select(e => new FieldError(ToFieldName(e.Property, bodyProperty), e.Message))]));
            }

            if (result.IsError)
            {
                // The body GlobalExceptionHandler writes for a business error, so clients read one shape.
                return Results.BadRequest(new ResultModel<string>(string.Empty, true, result.ErrorMessage));
            }

            return onSuccess is null ? Results.Ok(result) : onSuccess();
        }

        /// <summary>
        /// For integration handlers: the event bus dead-letters a message only when its handler
        /// throws, so without this a command that failed validation is acknowledged and lost. A
        /// failure the command's own handler returned does not throw: a saga step has already
        /// reported it, and its message must be acknowledged. The bus writes the exception's text to
        /// logs, spans and dead-letter headers, so it names fields and rules, never a message that may
        /// repeat a submitted value.
        /// </summary>
        public void ThrowIfInvalid()
        {
            if (result is { ValidationErrors.Count: > 0 })
            {
                throw new ValidationException($"Validation failed: {string.Join(", ", result.ValidationErrors)}");
            }
        }
    }

    /// <summary><c>Cart.Lines[1].ProductId</c> as the client sent it: <c>lines[1].productId</c>.</summary>
    private static string ToFieldName(string property, string? bodyProperty)
    {
        if (bodyProperty is not null && property.StartsWith($"{bodyProperty}.", StringComparison.Ordinal))
        {
            property = property[(bodyProperty.Length + 1)..];
        }

        return string.Join('.', property.Split('.').Select(JsonNamingPolicy.CamelCase.ConvertName));
    }

    /// <summary>A business error's body (<c>ResultModel&lt;string&gt;</c>) plus the errors.</summary>
    private sealed record InvalidRequestBody(string Data, bool IsError, string ErrorMessage, IReadOnlyList<FieldError> ValidationErrors);

    private sealed record FieldError(string Field, string Message);
}
