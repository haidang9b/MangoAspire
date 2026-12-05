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
}
