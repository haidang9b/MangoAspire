namespace Mango.Infrastructure.ProcessedMessages;

/// <summary>
/// Which messages a service has already processed. Keyed by message Id alone — the primary key —
/// so the existence check and the insert's conflict target agree; the type name is stored for
/// reading by hand.
/// </summary>
public interface IProcessedMessageRepository
{
    Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Records the message as processed, in the current transaction. Returns <see langword="false"/>
    /// if it was already recorded — including by a concurrent copy that committed first, which this
    /// call waits for — so the caller can skip it without an error.
    /// </summary>
    Task<bool> TryCreateAsync(Guid id, string typeName, CancellationToken cancellationToken = default);
}
