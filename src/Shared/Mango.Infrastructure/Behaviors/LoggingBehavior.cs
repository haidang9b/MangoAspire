using Mango.Core.Domain;
using Mango.Core.Extensions;
using Mediator.Abstractions;
using Microsoft.Extensions.Logging;

namespace Mango.Infrastructure.Behaviors;

public class LoggingBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse> where TRequest : IRequest<TResponse>
{
    private readonly ILogger<LoggingBehavior<TRequest, TResponse>> _logger;

    public LoggingBehavior(ILogger<LoggingBehavior<TRequest, TResponse>> logger)
    {
        _logger = logger;
    }

    public async Task<TResponse> HandleAsync(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        // Type name only, never the request: the checkout command carries the card number.
        var commandName = request.GetGenericTypeName();
        _logger.LogInformation("Handling command {CommandName}", commandName);
        TResponse val = await next();
        // The outcome only, never the response: a ResultModel is a record, and logging renders a
        // record with every property, so an order's customer name, email and phone reached the logs.
        _logger.LogInformation("Command {CommandName} handled - is error: {IsError}", commandName, (val as IResultModel)?.IsError);
        return val;
    }
}
