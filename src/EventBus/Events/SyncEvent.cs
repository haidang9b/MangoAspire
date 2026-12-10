namespace EventBus.Events;

/// <summary>The data a sync event carries: it names the row it replicates.</summary>
public interface ISyncData
{
    /// <summary>The source row's key, as text.</summary>
    string SyncKey { get; }
}

/// <summary>
/// A change to one replicated row, published through the outbox by the service that owns it.
/// </summary>
/// <param name="Epoch">Identifies the source's current history; a new epoch restarts <paramref name="Revision"/>.</param>
/// <param name="Revision">The row's change counter; a replica ignores an event not newer than what it holds.</param>
/// <param name="IsDeleted">The row was removed at the source.</param>
/// <param name="Data">The row's state after the change.</param>
public record SyncEvent<TData>(Guid Epoch, long Revision, bool IsDeleted, TData Data) : IntegrationEvent
    where TData : class, ISyncData;
