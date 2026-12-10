namespace Mango.Infrastructure.Sync;

/// <summary>
/// The single row of <c>sync_epoch</c>: a random id for the source database's current history.
/// </summary>
/// <remarks>
/// Revisions count per row inside one database, so they restart when the database is recreated. The
/// migration inserts the row and the database generates <see cref="Epoch"/>, so a recreated database
/// gets a new one; every sync event carries it, and consumers treat a new epoch as "start again".
/// </remarks>
public class SyncEpoch
{
    internal const int SingletonId = 1;

    public int Id { get; init; } = SingletonId;

    public Guid Epoch { get; init; }
}
