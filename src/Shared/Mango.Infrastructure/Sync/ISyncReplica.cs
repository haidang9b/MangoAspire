namespace Mango.Infrastructure.Sync;

/// <summary>
/// A consumer's copy of a row another service owns, kept in step by
/// <see cref="SyncEventHandler{TData, TReplica, TKey, TMapper, TDbContext}"/>.
/// </summary>
/// <remarks>
/// Register it with <see cref="SyncConsumerExtensions.AddSync{TData, TReplica, TKey, TMapper, TDbContext}"/>.
/// A delete keeps the row as a tombstone (<see cref="IsDeleted"/>), so an older event delivered late
/// cannot bring it back. Whether reads hide tombstones is each consumer's choice.
/// </remarks>
public interface ISyncReplica<TKey>
{
    /// <summary>The source row's key: its <see cref="EventBus.Events.ISyncData.SyncKey"/>, parsed.</summary>
    TKey Id { get; set; }

    /// <summary>The source's epoch at the last applied event; <see langword="null"/> for a row filled before epochs existed.</summary>
    Guid? SourceEpoch { get; set; }

    /// <summary>The last applied revision; <see langword="null"/> for a row filled before revisions existed, so the next event applies.</summary>
    long? SourceRevision { get; set; }

    /// <summary>The source row was deleted; this row is kept as its tombstone.</summary>
    bool IsDeleted { get; set; }
}
