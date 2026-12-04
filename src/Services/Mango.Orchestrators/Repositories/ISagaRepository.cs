namespace Mango.Orchestrators.Repositories;

public interface ISagaRepository
{
    Task<CheckoutSagaState> GetAsync(Guid correlationId);
    Task SaveAsync(CheckoutSagaState saga);

    /// <summary>The saga started by the given <c>CartCheckedOutEvent</c> id, if any.</summary>
    Task<CheckoutSagaState?> FindBySourceEventIdAsync(Guid sourceEventId);

    /// <summary>
    /// Inserts a new saga, unless one already exists for the same source event, or a saga that has
    /// not failed (running or completed) exists for the same cart. Returns <c>false</c> for such a
    /// duplicate.
    /// </summary>
    Task<bool> TryStartAsync(CheckoutSagaState saga);
}
