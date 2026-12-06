using Microsoft.Extensions.Options;

namespace Mango.Orchestrators.Sagas;

/// <summary>
/// Times out checkout sagas left waiting for a reply that never came (a dead-lettered command, an
/// outbox row that ended Failed): every <see cref="SagaTimeoutOptions.SweepInterval"/> it hands each
/// saga stuck longer than <see cref="SagaTimeoutOptions.Timeout"/> to
/// <see cref="ICheckoutSagaOrchestrator.TimeOutAsync"/>, which compensates it by state.
/// </summary>
/// <remarks>
/// <para>
/// It sweeps only once this service's event-bus consumer has been consuming without a break for a
/// whole <see cref="SagaTimeoutOptions.Timeout"/> (<see cref="IEventBusConsumerStatus.ConsumingSince"/>).
/// After an orchestrator restart or a broker outage,
/// the replies a saga waits for may still sit in the queue (or in another service's outbox); timing
/// sagas out before those had a full timeout to arrive would cancel orders that were paid.
/// </para>
/// <para>
/// Safe with several orchestrator instances: each saga is timed out in its own scope through the
/// orchestrator's guarded, <c>xmin</c>-checked save, so a second instance (or a late reply racing
/// the sweep) finds the saga moved on and does nothing.
/// </para>
/// </remarks>
public sealed class SagaTimeoutSweeper(
    IServiceScopeFactory scopeFactory,
    IEventBusConsumerStatus consumerStatus,
    IOptions<SagaTimeoutOptions> options,
    TimeProvider timeProvider,
    ILogger<SagaTimeoutSweeper> logger
) : BackgroundService
{
    private readonly SagaTimeoutOptions _options = options.Value;

    // Whether the last sweep was skipped, so pausing and resuming are logged once each.
    private bool _paused;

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
        var now = timeProvider.GetUtcNow();
        if (!ConsumedLongEnough(now))
        {
            return 0;
        }

        var stuckSince = now.UtcDateTime - _options.Timeout;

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
                if (await orchestrator.TimeOutAsync(sagaId, stuckSince, cancellationToken))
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

    /// <summary>
    /// True once the consumer has received without a break for a whole timeout, so any reply that was
    /// waiting when it (re)started has had a full timeout to arrive.
    /// </summary>
    private bool ConsumedLongEnough(DateTimeOffset now)
    {
        var consumingSince = consumerStatus.ConsumingSince;
        var ready = consumingSince is { } since && now - since >= _options.Timeout;

        if (!ready && !_paused)
        {
            logger.LogInformation("Saga timeout sweep paused until the event-bus consumer has consumed for {Timeout} without a break (consuming since {ConsumingSince})",
                _options.Timeout, consumingSince?.ToString("o") ?? "not consuming");
        }
        else if (ready && _paused)
        {
            logger.LogInformation("Saga timeout sweep resumed: the event-bus consumer has consumed since {ConsumingSince:o}", consumingSince);
        }

        _paused = !ready;
        return ready;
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
