using EventBus.Abstractions;
using EventBus.Events;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Mango.Infrastructure.Sync;

/// <summary>
/// Asks the source for a snapshot of every type this service replicates each time its event-bus
/// consumer starts consuming: at start-up and after every reconnect. That repairs a new or wiped copy,
/// events published while the broker was restarting, and dead-lettered updates.
/// </summary>
/// <remarks>
/// It watches <see cref="IEventBusConsumerStatus.ConsumingSince"/>, which is set only once this
/// service's queues are bound, so the snapshot cannot miss them. It publishes directly rather than
/// through the outbox, because it is a hosted service and pairs with no database write. A publish that
/// fails (no source has bound its queue yet, or the broker is away) is retried with backoff until it
/// succeeds or the host stops, so start order does not matter.
/// </remarks>
public sealed class SyncSnapshotRequester(
    IEventBusConsumerStatus consumerStatus,
    IEventBus eventBus,
    IOptions<SyncSnapshotRequestOptions> options,
    IHostEnvironment environment,
    TimeProvider timeProvider,
    ILogger<SyncSnapshotRequester> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan FirstRetryDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(30);

    /// <summary>Consecutive failed attempts from which every failure is logged as an error.</summary>
    public const int ErrorAfterAttempts = 10;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        DateTimeOffset? requestedFor = null;

        try
        {
            while (true)
            {
                // A new value is a new consuming period: a start, or a reconnect.
                if (consumerStatus.ConsumingSince is { } since && since != requestedFor)
                {
                    await RequestSnapshotAsync(stoppingToken);
                    requestedFor = since;
                }

                await Task.Delay(PollInterval, timeProvider, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host is stopping.
        }
    }

    private async Task RequestSnapshotAsync(CancellationToken stoppingToken)
    {
        var request = new SyncSnapshotRequestedEvent(environment.ApplicationName, [.. options.Value.DataTypes]);
        var dataTypes = string.Join(", ", request.DataTypes);
        var retryDelay = FirstRetryDelay;
        var failures = 0;

        while (true)
        {
            try
            {
                await eventBus.PublishAsync(request, stoppingToken);
                logger.LogInformation("Requested a snapshot of {DataTypes}", dataTypes);
                return;
            }
            catch (UnroutableEventException)
            {
                failures++;
                logger.Log(FailureLevel(failures), "No source has subscribed to the snapshot request for {DataTypes} yet; retrying in {Delay}s",
                    dataTypes, retryDelay.TotalSeconds);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                // Usually the broker is away, and the bus has already retried. Anything else is retried
                // too: a hosted service that threw would stop the host.
                failures++;
                logger.Log(FailureLevel(failures), ex, "Could not publish the snapshot request for {DataTypes}; retrying in {Delay}s",
                    dataTypes, retryDelay.TotalSeconds);
            }

            await Task.Delay(retryDelay, timeProvider, stoppingToken);
            retryDelay = retryDelay * 2 < MaxRetryDelay ? retryDelay * 2 : MaxRetryDelay;
        }
    }

    // Retrying never stops, but a source that stays away is something an operator should see. From the
    // tenth consecutive failure on, every failure is an error (one line per 30 s at the capped delay), so
    // the alert does not flip back to a warning between retries.
    private static LogLevel FailureLevel(int failures)
        => failures >= ErrorAfterAttempts ? LogLevel.Error : LogLevel.Warning;
}
