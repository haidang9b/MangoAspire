using FluentValidation;
using Mango.Core.Domain;
using Microsoft.AspNetCore.Http;

namespace Mango.Infrastructure.Extensions;

public static class ResultModelExtensions
{
    extension<T>(ResultModel<T> result) where T : notnull
    {
        /// <summary>
        /// The response for a request that a route sent: 400 when it failed, else
        /// <paramref name="onSuccess"/>, or 200 with the result. <paramref name="onSuccess"/> is a
        /// delegate because it may read input that failed validation.
        /// </summary>
        public IResult ToHttpResult(Func<IResult>? onSuccess = null)
        {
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
        /// reported it, and its message must be acknowledged.
        /// </summary>
        public void ThrowIfInvalid()
        {
            if (result is { IsValidationError: true })
            {
                throw new ValidationException(result.ErrorMessage);
            }
        }
    }
}
