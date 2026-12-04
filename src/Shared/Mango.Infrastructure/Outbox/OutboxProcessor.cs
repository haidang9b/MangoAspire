using EventBus.Abstractions;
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
/// <see cref="OutboxOptions.ClaimDuration"/> and the row is picked up again.
/// </remarks>
public sealed class OutboxProcessor<TDbContext>(
    TDbContext dbContext,
    IEventBus eventBus,
    IOptions<OutboxOptions> options,
    TimeProvider timeProvider,
    ILogger<OutboxProcessor<TDbContext>> logger)
    where TDbContext : DbContext
{
    private const int PruneBatchSize = 500;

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

            message.Claim(UtcNow(), _options.ClaimDuration);
            if (!await TrySaveAsync(message, cancellationToken))
            {
                continue;
            }

            await PublishAsync(message);
        }

        return due.Count;
    }

    /// <summary>Deletes Published rows older than the retention period. Failed rows are kept.</summary>
    public async Task<int> PruneAsync(CancellationToken cancellationToken)
    {
        var cutoff = UtcNow() - _options.PublishedRetention;
        var pruned = 0;

        while (true)
        {
            var expired = await dbContext.Set<OutboxMessage>()
                .Where(m => m.State == OutboxMessageState.Published && m.PublishedAt < cutoff)
                .OrderBy(m => m.CreatedAt)
                .Take(PruneBatchSize)
                .ToListAsync(cancellationToken);

            if (expired.Count == 0)
            {
                break;
            }

            dbContext.Set<OutboxMessage>().RemoveRange(expired);

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                // Another instance is pruning the same rows; leave the rest to it.
                dbContext.ChangeTracker.Clear();
                break;
            }

            pruned += expired.Count;
            dbContext.ChangeTracker.Clear();

            if (expired.Count < PruneBatchSize)
            {
                break;
            }
        }

        if (pruned > 0)
        {
            logger.LogInformation("Pruned {Count} published outbox messages older than {Cutoff}", pruned, cutoff);
        }

        return pruned;
    }

    private async Task PublishAsync(OutboxMessage message)
    {
        try
        {
            await eventBus.PublishAsync(message.Deserialize());
            message.MarkPublished(UtcNow());
        }
        catch (Exception ex)
        {
            message.MarkAttemptFailed(UtcNow(), $"{ex.GetType().Name}: {ex.Message}", _options.MaxAttempts, _options.RetryDelay);

            // Never log the payload: some events carry card data.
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

        // Not cancellable: once the broker has the event, recording that matters more than a fast
        // shutdown. A lost outcome only means the row is published again after its claim expires.
        await TrySaveAsync(message, CancellationToken.None);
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
