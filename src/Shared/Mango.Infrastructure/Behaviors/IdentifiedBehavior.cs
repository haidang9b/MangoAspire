using Mango.Core.Domain;
using Mango.Infrastructure.ProcessedMessages;
using Mediator.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Mango.Infrastructure.Behaviors;

/// <summary>
/// Skips a command whose Id has already been processed. Register it <b>after</b> the transaction
/// behaviour (Logging → Validation → Tx → Identified → handler), so the processed-message row
/// commits in the same transaction as the command's changes and outbox rows, or not at all.
/// </summary>
public class IdentifiedBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse> where TRequest : IRequest<TResponse>
{
    private readonly ILogger<IdentifiedBehavior<TRequest, TResponse>> _logger;

    private IProcessedMessageRepository? _processedMessageRepository;

    public IdentifiedBehavior(ILogger<IdentifiedBehavior<TRequest, TResponse>> logger, IServiceProvider serviceProvider)
    {
        _logger = logger;
        _processedMessageRepository = serviceProvider.GetService<IProcessedMessageRepository>();
    }

    public async Task<TResponse> HandleAsync(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        if (_processedMessageRepository is null)
        {
            return await next();
        }

        if (request is IIdentifiedCommand identifiedCommand)
        {
            var typeName = typeof(TRequest).FullName!;

            _logger.LogDebug("Checking if command {CommandType} {CommandId} has been processed", typeName, identifiedCommand.Id);

            // Record first: the insert doubles as a lock. A concurrent copy of the same command waits
            // for this transaction and then finds the row, so only one copy ever runs the handler.
            if (await _processedMessageRepository.ExistsAsync(identifiedCommand.Id, cancellationToken)
                || !await _processedMessageRepository.TryCreateAsync(identifiedCommand.Id, typeName, cancellationToken))
            {
                // Expected on redelivery: acknowledge with the command's own default result. Logged at
                // Information, unlike the per-command lines: duplicates are rare and show at-least-once
                // delivery at work when diagnosing it.
                _logger.LogInformation("Command {CommandType} {CommandId} has already been processed", typeName, identifiedCommand.Id);
                return (TResponse)identifiedCommand.CreateDefaultResult();
            }

            var val = await next();
            _logger.LogDebug("Command {CommandType} {CommandId} has been processed", typeName, identifiedCommand.Id);
            return val;
        }

        return await next();
    }
}
