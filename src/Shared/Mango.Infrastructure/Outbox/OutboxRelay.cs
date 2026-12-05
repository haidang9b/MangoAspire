using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Mango.Infrastructure.Outbox;

/// <summary>
/// Publishes a service's outbox rows in the background. A commit that wrote outbox rows wakes it at
/// once (<see cref="OutboxInterceptor"/>); otherwise it polls every
/// <see cref="OutboxOptions.PollInterval"/>, which also picks up retries. Published rows are pruned
/// every <see cref="OutboxOptions.PruneInterval"/>.
/// </summary>
public sealed class OutboxRelay<TDbContext>(
    IServiceScopeFactory scopeFactory,
    OutboxSignal signal,
    IOptions<OutboxOptions> options,
    TimeProvider timeProvider,
    ILogger<OutboxRelay<TDbContext>> logger)
    : BackgroundService
    where TDbContext : DbContext
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Let the host finish starting before the first database round trip.
        await Task.Yield();

        var settings = options.Value;
        var nextPruneAt = timeProvider.GetUtcNow();

        while (!stoppingToken.IsCancellationRequested)
        {
            var due = 0;

            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var processor = scope.ServiceProvider.GetRequiredService<OutboxProcessor<TDbContext>>();

                due = await processor.PublishPendingAsync(stoppingToken);

                if (timeProvider.GetUtcNow() >= nextPruneAt)
                {
                    await processor.PruneAsync(stoppingToken);
                    nextPruneAt = timeProvider.GetUtcNow() + settings.PruneInterval;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // Usually the database is unreachable. Nothing is lost: the rows wait in the outbox.
                logger.LogError(ex, "Outbox relay pass for {DbContext} failed", typeof(TDbContext).Name);
            }

            // A full batch means more rows may already be due, so go straight round again.
            if (due >= settings.BatchSize)
            {
                continue;
            }

            try
            {
                await signal.WaitAsync(settings.PollInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }
}
