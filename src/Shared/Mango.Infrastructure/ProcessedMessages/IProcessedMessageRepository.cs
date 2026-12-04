namespace Mango.Infrastructure.ProcessedMessages;

public interface IProcessedMessageRepository
{
    Task<bool> ExistsAsync(Guid id, string typeName);

    /// <summary>
    /// Records the message as processed, in the current transaction. Returns <see langword="false"/>
    /// if it was already recorded — including by a concurrent copy that committed first, which this
    /// call waits for — so the caller can skip it without an error.
    /// </summary>
    Task<bool> TryCreateAsync(Guid id, string typeName, CancellationToken cancellationToken = default);
}
