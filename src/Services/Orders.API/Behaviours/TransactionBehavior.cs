using Mango.Infrastructure;
using Microsoft.EntityFrameworkCore;
using System.Data;
using System.Text.Json;

namespace Orders.API.Behaviours;

public class TransactionBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : class, IRequest<TResponse>
    where TResponse : class
{
    private readonly IDbFacadeResolver _dbFacadeResolver;

    private readonly ILogger<TransactionBehavior<TRequest, TResponse>> _logger;

    public TransactionBehavior(
        IDbFacadeResolver dbFacadeResolver,
        ILogger<TransactionBehavior<TRequest, TResponse>> logger
    )
    {
        _dbFacadeResolver = dbFacadeResolver ?? throw new ArgumentNullException(nameof(dbFacadeResolver));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<TResponse> HandleAsync(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        if (request is not ITransactionRequest)
        {
            return await next();
        }

        _logger.LogInformation("{Prefix} Handled command {MediatRRequest}", nameof(TransactionBehavior<TRequest, TResponse>), typeof(TRequest).FullName);
        _logger.LogDebug("{Prefix} Handled command {MediatRRequest} with content {RequestContent}", nameof(TransactionBehavior<TRequest, TResponse>), typeof(TRequest).FullName, JsonSerializer.Serialize(request));
        _logger.LogInformation("{Prefix} Open the transaction for {MediatRRequest}", nameof(TransactionBehavior<TRequest, TResponse>), typeof(TRequest).FullName);

        if (_dbFacadeResolver.Database.CurrentTransaction != null)
        {
            return await next();
        }

        var strategy = _dbFacadeResolver.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            // A retried attempt must start clean: entities tracked by a failed attempt (an order,
            // an Added outbox row) would otherwise be saved a second time.
            _dbFacadeResolver.ChangeTracker.Clear();

            var response = default(TResponse);
            var typeName = typeof(TRequest).Name;

            // Achieving atomicity
            await using var transaction = await _dbFacadeResolver.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            using (_logger.BeginScope(new List<KeyValuePair<string, object>> { new("TransactionContext", transaction.TransactionId) }))
            {
                _logger.LogInformation("Begin transaction {TransactionId} for {CommandName} ({@Command})", transaction.TransactionId, typeName, request);

                response = await next();

                _logger.LogInformation("Commit transaction {TransactionId} for {CommandName}", transaction.TransactionId, typeName);

                // Events the handler enqueued commit with it; the outbox relay publishes them.
                await transaction.CommitAsync(cancellationToken);
            }

            return response;
        });
    }
}
