namespace Mango.Infrastructure.Outbox;

/// <summary>Relay settings, bound from the <c>Outbox</c> configuration section and validated at startup.</summary>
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
    /// The longest one publish may take, the event bus's own retries included. The relay cancels
    /// the publish after this and records a failed attempt.
    /// </summary>
    public TimeSpan PublishTimeout { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// How long a claim lasts before another relay may take the row over. Must exceed
    /// <see cref="PublishTimeout"/>, or a slow publish could be claimed and published a second time.
    /// </summary>
    public TimeSpan ClaimDuration { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Publish attempts before a row is marked Failed. The defaults retry for about an hour.</summary>
    public int MaxAttempts { get; set; } = 20;

    public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromSeconds(1);

    public TimeSpan RetryMaxDelay { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// How long Published rows are kept. Short on purpose: some payloads carry personal or card data.
    /// </summary>
    public TimeSpan PublishedRetention { get; set; } = TimeSpan.FromDays(1);

    /// <summary>
    /// How long a Failed row keeps its payload. After that the payload is cleared and the metadata
    /// (type, attempts, last error) stays; Failed rows themselves are never deleted.
    /// </summary>
    public TimeSpan FailedContentRetention { get; set; } = TimeSpan.FromDays(7);

    public TimeSpan PruneInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Exponential backoff after the given number of attempts, capped at <see cref="RetryMaxDelay"/>.</summary>
    public TimeSpan RetryDelay(int attempts)
    {
        var delay = RetryBaseDelay.TotalMilliseconds * Math.Pow(2, Math.Max(0, attempts - 1));

        return TimeSpan.FromMilliseconds(Math.Min(delay, RetryMaxDelay.TotalMilliseconds));
    }

    /// <summary>
    /// False for settings that would break the relay: a zero batch spins in a tight loop, and a
    /// claim shorter than the publish timeout lets two relays publish the same row.
    /// </summary>
    public bool IsValid()
        => BatchSize > 0
            && MaxAttempts > 0
            && PollInterval > TimeSpan.Zero
            && PublishTimeout > TimeSpan.Zero
            && ClaimDuration > PublishTimeout
            && RetryBaseDelay > TimeSpan.Zero
            && RetryMaxDelay >= RetryBaseDelay
            && PublishedRetention > TimeSpan.Zero
            && FailedContentRetention > TimeSpan.Zero
            && PruneInterval > TimeSpan.Zero;
}
