using Mango.Infrastructure.Outbox;

namespace Mango.Orchestrators.Repositories;

public interface ISagaRepository
{
    Task<CheckoutSagaState> GetAsync(Guid correlationId);

    /// <summary>
    /// Saves a transition of a started saga together with anything enqueued in the outbox since the
    /// last save; sagas are created only by <see cref="TryStartAsync"/>. Throws
    /// <c>DbUpdateConcurrencyException</c> when a concurrent update got there first (a stale
    /// <c>xmin</c>, or the same step's command Id already committed on <c>pk_outbox_messages</c>);
    /// the change tracker is then empty, so the next <see cref="GetAsync"/> reads the current row and
    /// nothing from this attempt is saved later. Any other unique violation propagates unchanged.
    /// </summary>
    Task SaveAsync(CheckoutSagaState saga);

    /// <summary>The saga started by the given <c>CartCheckedOutEvent</c> id, if any.</summary>
    Task<CheckoutSagaState?> FindBySourceEventIdAsync(Guid sourceEventId);

    /// <summary>
    /// Inserts a new saga, unless one already exists for the same source event, or a saga that has
    /// not failed (running or completed) exists for the same cart. Returns <c>false</c> for such a
    /// duplicate, with the change tracker cleared, so the commands the caller enqueued for this start
    /// are never saved.
    /// </summary>
    Task<bool> TryStartAsync(CheckoutSagaState saga);

    /// <summary>
    /// Ids of sagas in one of <see cref="CheckoutSagaState.TimeoutStatuses"/> whose last update is
    /// older than <paramref name="stuckSince"/>, longest-waiting first, at most <paramref name="max"/>.
    /// Read without tracking: each saga is then timed out in its own scope.
    /// </summary>
    Task<IReadOnlyList<Guid>> FindStuckAsync(DateTime stuckSince, int max, CancellationToken cancellationToken = default);

    /// <summary>The outbox state of a command the saga enqueued, or <c>null</c> when it is not (or no longer) stored.</summary>
    Task<OutboxMessageState?> FindCommandStateAsync(Guid commandId);

    /// <summary>
    /// For a saga timing out: if the command it waits on never left the outbox (Pending or Failed),
    /// marks the row for deletion, so the next <see cref="SaveAsync"/> removes it together with the
    /// compensation and it is never published. Its concurrency stamp turns a relay claim in between
    /// into a lost race (<c>DbUpdateConcurrencyException</c>).
    /// </summary>
    Task<UnsentCommand> DiscardUnsentCommandAsync(Guid commandId);
}

/// <summary>What <see cref="ISagaRepository.DiscardUnsentCommandAsync"/> found for a timed-out step's command.</summary>
public enum UnsentCommand
{
    /// <summary>Published, or not stored: it went out, so its reply may still come.</summary>
    AlreadySent = 0,

    /// <summary>Still Pending or Failed: deleted by the next save, so it is never published.</summary>
    Discarded,

    /// <summary>Claimed by a relay that is publishing it now: leave the saga for the next sweep.</summary>
    BeingPublished
}
