using Mango.Core.Domain;
using Mediator.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Data;

namespace Mango.Infrastructure.Behaviors;

public class TxBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : class, IRequest<TResponse>
    where TResponse : class
{
    private readonly IDbFacadeResolver _dbFacadeResolver;

    private readonly ILogger<TxBehavior<TRequest, TResponse>> _logger;

    public TxBehavior(
        IDbFacadeResolver dbFacadeResolver,
        ILogger<TxBehavior<TRequest, TResponse>> logger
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

        // Type name only, never the request body: commands carry customer data (names, email,
        // the payment token).
        _logger.LogInformation("{Prefix} Handled command {MediatRRequest}", nameof(TxBehavior<TRequest, TResponse>), typeof(TRequest).FullName);
        _logger.LogInformation("{Prefix} Open the transaction for {MediatRRequest}", nameof(TxBehavior<TRequest, TResponse>), typeof(TRequest).FullName);

        if (_dbFacadeResolver.Database.CurrentTransaction != null)
        {
            return await next();
        }

        var strategy = _dbFacadeResolver.Database.CreateExecutionStrategy();

        // The token overload, so a shutdown also cancels the retry delay between attempts (up to
        // 10 s with EnableRetryOnFailure) instead of sleeping through it.
        return await strategy.ExecuteAsync(async ct =>
        {
            // A retried attempt must start clean: entities tracked by a failed attempt (already
            // decremented stock, an Added outbox row) would otherwise be saved a second time.
            _dbFacadeResolver.ChangeTracker.Clear();

            // Achieving atomicity
            await using var transaction = await _dbFacadeResolver.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

            var response = await next();
            _logger.LogInformation("{Prefix} Executed the {MediatRRequest} request", nameof(TxBehavior<TRequest, TResponse>), typeof(TRequest).FullName);

            await transaction.CommitAsync(ct);

            return response;
        }, cancellationToken);
    }
}
