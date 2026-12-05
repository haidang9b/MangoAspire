using Microsoft.Extensions.Options;

namespace Mango.Orchestrators.Sagas;

/// <summary>
/// Times out checkout sagas left waiting for a reply that never came (a dead-lettered command, an
/// outbox row that ended Failed): every <see cref="SagaTimeoutOptions.SweepInterval"/> it hands each
/// saga stuck longer than <see cref="SagaTimeoutOptions.Timeout"/> to
/// <see cref="ICheckoutSagaOrchestrator.TimeOutAsync"/>, which compensates it by state.
/// </summary>
/// <remarks>
/// Safe with several orchestrator instances: each saga is timed out in its own scope through the
/// orchestrator's guarded, <c>xmin</c>-checked save, so a second instance (or a late reply racing
/// the sweep) finds the saga moved on and does nothing.
/// </remarks>
public sealed class SagaTimeoutSweeper(
    IServiceScopeFactory scopeFactory,
    IOptions<SagaTimeoutOptions> options,
    TimeProvider timeProvider,
    ILogger<SagaTimeoutSweeper> logger
) : BackgroundService
{
    private readonly SagaTimeoutOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_options.SweepInterval, timeProvider);
        do
        {
            try
            {
                await SweepAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // The database may be down; the next sweep tries again.
                logger.LogError(ex, "Saga timeout sweep failed; retrying in {SweepInterval}", _options.SweepInterval);
            }
        }
        while (await WaitForNextSweepAsync(timer, stoppingToken));
    }

    /// <summary>Times out one batch of stuck sagas; returns how many it compensated.</summary>
    internal async Task<int> SweepAsync(CancellationToken cancellationToken)
    {
        var stuckSince = timeProvider.GetUtcNow().UtcDateTime - _options.Timeout;

        IReadOnlyList<Guid> stuck;
        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            stuck = await scope.ServiceProvider.GetRequiredService<ISagaRepository>()
                .FindStuckAsync(stuckSince, _options.BatchSize, cancellationToken);
        }

        var compensated = 0;
        foreach (var sagaId in stuck)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                // A scope per saga: a lost race clears that scope's change tracker, outbox rows included.
                await using var scope = scopeFactory.CreateAsyncScope();
                var orchestrator = scope.ServiceProvider.GetRequiredService<ICheckoutSagaOrchestrator>();
                if (await orchestrator.TimeOutAsync(sagaId, stuckSince))
                {
                    compensated++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Saga {SagaId}: could not time it out; the next sweep tries again", sagaId);
            }
        }

        if (stuck.Count > 0)
        {
            logger.LogInformation("Saga timeout sweep: {Stuck} stuck since {StuckSince:o}, {Compensated} compensated",
                stuck.Count, stuckSince, compensated);
        }

        return compensated;
    }

    private static async Task<bool> WaitForNextSweepAsync(PeriodicTimer timer, CancellationToken stoppingToken)
    {
        try
        {
            return await timer.WaitForNextTickAsync(stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
