namespace Mango.Infrastructure.Sync;

/// <summary>
/// What <see cref="SyncSnapshotRequester"/> asks the source for. Each
/// <see cref="SyncConsumerExtensions.AddSync{TData, TReplica, TKey, TMapper, TDbContext}"/> call adds
/// its data type.
/// </summary>
public sealed class SyncSnapshotRequestOptions
{
    /// <summary>The sync names (<c>typeof(TData).Name</c>) this service replicates, in registration order.</summary>
    public List<string> DataTypes { get; } = [];
}
