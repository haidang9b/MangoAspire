using EventBus.Abstractions;
using Mango.Core.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Mango.Infrastructure.Outbox;

/// <summary>
/// One relay pass over a service's outbox: claim the rows that are due, publish them, and record
/// the outcome. Runs in its own DI scope, so it never shares a <see cref="DbContext"/> with a request.
/// </summary>
/// <remarks>
/// A claim is a compare-and-set on <see cref="OutboxMessage.ConcurrencyStamp"/>: if two relays
/// (two instances of the service) pick the same row, one save fails with a concurrency conflict and
/// that relay skips the row. A crashed relay's claim expires after
/// <see cref="OutboxOptions.ClaimDuration"/> and the row is picked up again; each claim counts as an
/// attempt, so a row that keeps crashing the relay ends up Failed.
/// </remarks>
public sealed class OutboxProcessor<TDbContext>(
    TDbContext dbContext,
    IEventBus eventBus,
    IOptions<OutboxOptions> options,
    TimeProvider timeProvider,
    ILogger<OutboxProcessor<TDbContext>> logger)
    where TDbContext : DbContext
{
    private const int CleanupBatchSize = 500;

    private readonly OutboxOptions _options = options.Value;

    /// <summary>Publishes the rows that are due. Returns how many were due, up to the batch size.</summary>
    public async Task<int> PublishPendingAsync(CancellationToken cancellationToken)
    {
        var now = UtcNow();

        var due = await dbContext.Set<OutboxMessage>()
            .Where(m => (m.State == OutboxMessageState.Pending || m.State == OutboxMessageState.InProgress)
                && m.NextAttemptAt <= now)
            .OrderBy(m => m.CreatedAt)
            .Take(_options.BatchSize)
            .ToListAsync(cancellationToken);

        foreach (var message in due)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (message.Attempts >= _options.MaxAttempts)
            {
                // Only an expired claim gets here: every earlier claim ended without an outcome.
                message.MarkAbandoned();
                if (await TrySaveAsync(message, cancellationToken))
                {
                    logger.LogError("Outbox message {MessageId} ({EventType}) was claimed {Attempts} times without an outcome and will not be retried",
                        message.Id, message.EventType, message.Attempts);
                }

                continue;
            }

            message.Claim(UtcNow(), _options.ClaimDuration);
            if (!await TrySaveAsync(message, cancellationToken))
            {
                continue;
            }

            await PublishAsync(message, cancellationToken);

            // Not cancellable: once the broker has the event, recording that matters more than a fast
            // shutdown. A lost outcome only means the row is published again after its claim expires.
            await TrySaveAsync(message, CancellationToken.None);
        }

        return due.Count;
    }

    /// <summary>
    /// Deletes Published rows older than <see cref="OutboxOptions.PublishedRetention"/> and clears
    /// the payload of Failed rows older than <see cref="OutboxOptions.FailedContentRetention"/>.
    /// Returns how many rows were deleted.
    /// </summary>
    public async Task<int> PruneAsync(CancellationToken cancellationToken)
    {
        var now = UtcNow();
        var publishedCutoff = now - _options.PublishedRetention;
        var failedCutoff = now - _options.FailedContentRetention;

        var pruned = await ProcessInBatchesAsync(
            m => m.State == OutboxMessageState.Published && m.PublishedAt < publishedCutoff,
            batch => dbContext.Set<OutboxMessage>().RemoveRange(batch),
            cancellationToken);

        var redacted = await ProcessInBatchesAsync(
            m => m.State == OutboxMessageState.Failed && m.Content != null && m.CreatedAt < failedCutoff,
            batch => batch.ForEach(m => m.RedactContent()),
            cancellationToken);

        if (pruned > 0 || redacted > 0)
        {
            logger.LogInformation("Outbox cleanup: deleted {Pruned} published messages, cleared the payload of {Redacted} failed messages",
                pruned, redacted);
        }

        return pruned;
    }

    private async Task<int> ProcessInBatchesAsync(
        System.Linq.Expressions.Expression<Func<OutboxMessage, bool>> filter,
        Action<List<OutboxMessage>> change,
        CancellationToken cancellationToken)
    {
        var total = 0;

        while (true)
        {
            var batch = await dbContext.Set<OutboxMessage>()
                .Where(filter)
                .OrderBy(m => m.CreatedAt)
                .Take(CleanupBatchSize)
                .ToListAsync(cancellationToken);

            if (batch.Count == 0)
            {
                break;
            }

            change(batch);

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                // Another instance is cleaning up the same rows; leave the rest to it.
                dbContext.ChangeTracker.Clear();
                break;
            }

            total += batch.Count;
            dbContext.ChangeTracker.Clear();

            if (batch.Count < CleanupBatchSize)
            {
                break;
            }
        }

        return total;
    }

    /// <summary>
    /// Publishes the row and records the outcome on it, without saving. Runs in the trace that
    /// enqueued the event (<see cref="OutboxTelemetry"/>), so the publish and a failed attempt's log
    /// line belong to it; the save that follows does not.
    /// </summary>
    private async Task PublishAsync(OutboxMessage message, CancellationToken stoppingToken)
    {
        using var activity = OutboxTelemetry.StartRelayActivity(message);

        try
        {
            // Bounded, so a broker that never confirms cannot keep the row past its claim.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            timeout.CancelAfter(_options.PublishTimeout);

            await eventBus.PublishAsync(message.Deserialize(), timeout.Token);
            message.MarkPublished(UtcNow());
        }
        catch (UnroutableEventException ex)
        {
            activity?.SetExceptionTags(ex);

            // No consumer has bound its queue yet. Never Failed: retry at the longest delay, and
            // warn every time so a missing consumer is visible.
            message.MarkUnroutable(UtcNow(), $"{nameof(UnroutableEventException)}: {ex.Message}", _options.RetryMaxDelay);
            logger.LogWarning("Outbox message {MessageId} ({EventType}) was not routed to any queue; next attempt at {NextAttemptAt:O}",
                message.Id, message.EventType, message.NextAttemptAt);
        }
        catch (Exception ex)
        {
            // A shutdown is not a failed publish, so it does not mark the checkout's trace Error.
            if (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                activity?.SetExceptionTags(ex);
            }

            var error = ex is OperationCanceledException && !stoppingToken.IsCancellationRequested
                ? $"Publish timed out after {_options.PublishTimeout}"
                : $"{ex.GetType().Name}: {ex.Message}";
            message.MarkAttemptFailed(UtcNow(), error, _options.MaxAttempts, _options.RetryDelay);

            // Never log the payload: some events carry personal data.
            if (message.State == OutboxMessageState.Failed)
            {
                logger.LogError(ex, "Outbox message {MessageId} ({EventType}) failed {Attempts} times and will not be retried",
                    message.Id, message.EventType, message.Attempts);
            }
            else
            {
                logger.LogWarning(ex, "Outbox message {MessageId} ({EventType}) failed attempt {Attempts}; next attempt at {NextAttemptAt:O}",
                    message.Id, message.EventType, message.Attempts, message.NextAttemptAt);
            }
        }
    }

    private async Task<bool> TrySaveAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another relay changed the row first and owns it now.
            dbContext.Entry(message).State = EntityState.Detached;
            logger.LogDebug("Outbox message {MessageId} was claimed by another relay", message.Id);
            return false;
        }
    }

    private DateTime UtcNow() => timeProvider.GetUtcNow().UtcDateTime;
}
