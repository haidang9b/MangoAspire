namespace Mango.Infrastructure.Outbox;

/// <summary>Relay settings, bound from the <c>Outbox</c> configuration section.</summary>
public class OutboxOptions
{
    public const string SectionName = "Outbox";

    /// <summary>Rows claimed per pass.</summary>
    public int BatchSize { get; set; } = 20;

    /// <summary>
    /// How long the relay sleeps when nothing woke it. A commit wakes it at once; the poll picks
    /// up retries whose delay has passed and rows written by other instances.
    /// </summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long a claim lasts before another relay may take the row over. Keep it above the event
    /// bus's worst-case publish time, its own retries included (about three minutes for RabbitMQ
    /// with the default <c>EventBus:RetryCount</c> of 10).
    /// </summary>
    public TimeSpan ClaimDuration { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Publish attempts before a row is marked Failed. The defaults retry for about an hour.</summary>
    public int MaxAttempts { get; set; } = 20;

    public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromSeconds(1);

    public TimeSpan RetryMaxDelay { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// How long Published rows are kept. Short on purpose: some payloads carry card data.
    /// Failed rows are never pruned.
    /// </summary>
    public TimeSpan PublishedRetention { get; set; } = TimeSpan.FromDays(1);

    public TimeSpan PruneInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Exponential backoff after the given number of failed attempts, capped at <see cref="RetryMaxDelay"/>.</summary>
    public TimeSpan RetryDelay(int attempts)
    {
        var delay = RetryBaseDelay.TotalMilliseconds * Math.Pow(2, Math.Max(0, attempts - 1));

        return TimeSpan.FromMilliseconds(Math.Min(delay, RetryMaxDelay.TotalMilliseconds));
    }
}
