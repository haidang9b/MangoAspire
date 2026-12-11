using EventBus.Events;

namespace Mango.Infrastructure.Sync;

/// <summary>
/// Publishes a sync source's state for a write the change tracker does not see.
/// </summary>
/// <remarks>
/// <see cref="SyncInterceptor"/> covers every tracked save. A path that bypasses tracking
/// (<c>ExecuteUpdateAsync</c>, raw SQL) bumps <c>revision</c> in its own statement, reads the row back,
/// and calls <see cref="EnqueueCurrent{TData}"/> before saving.
/// </remarks>
public interface ISyncOutbox
{
    /// <summary>
    /// Adds a <see cref="SyncEvent{TData}"/> for <paramref name="entity"/> at its current revision,
    /// without bumping it. Nothing is written until the caller saves.
    /// </summary>
    void EnqueueCurrent<TData>(ISyncSource<TData> entity) where TData : class, ISyncData;
}
