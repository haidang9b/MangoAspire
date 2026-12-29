using FluentValidation;
using Mango.Core.Domain;
using Mango.Core.Extensions;
using Mediator.Abstractions;
using Microsoft.Extensions.Logging;

namespace Mango.Infrastructure.Behaviors;

/// <summary>
/// Runs the request's validators and, when a rule fails, returns a failed result with every error
/// instead of calling the handler. Nothing is thrown, so this is the only place that logs the failure.
/// </summary>
public class ValidationBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TResponse : IResultModel<TResponse>
{
    private readonly IEnumerable<IValidator<TRequest>> _validators;

    private readonly ILogger<ValidationBehavior<TRequest, TResponse>> _logger;
    public ValidationBehavior(IEnumerable<IValidator<TRequest>> validators, ILogger<ValidationBehavior<TRequest, TResponse>> logger)
    {
        _validators = validators;
        _logger = logger;
    }

    public async Task<TResponse> HandleAsync(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        if (!_validators.Any())
        {
            return await next();
        }

        var context = new ValidationContext<TRequest>(request);

        // Type name only, never the request: the checkout command carries the card number.
        _logger.LogDebug("Validating command {CommandName}", request!.GetGenericTypeName());

        var validationResults = await Task.WhenAll(_validators.Select(v => v.ValidateAsync(context, cancellationToken)));
        var errors = validationResults
            .SelectMany(r => r.Errors)
            .Where(f => f != null)
            .Select(f => new ValidationError(f.PropertyName, f.ErrorCode, f.ErrorMessage))
            .ToList();

        if (errors.Count != 0)
        {
            // Joins ValidationError.ToString(), the field and the rule only: some messages repeat the
            // submitted value, which can be customer data.
            _logger.LogWarning("Command {CommandName} failed validation: {FailedRules}",
                typeof(TRequest).FullName,
                string.Join(", ", errors));

            return TResponse.Invalid(errors);
        }

        return await next();
    }
}
