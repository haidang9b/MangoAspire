namespace Mango.Orchestrators.Repositories;

public interface ISagaRepository
{
    Task<CheckoutSagaState> GetAsync(Guid correlationId);
    Task SaveAsync(CheckoutSagaState saga);

    /// <summary>
    /// Inserts a new saga, unless one already exists for the same source event or an unfinished
    /// one exists for the same cart. Returns <c>false</c> for such a duplicate.
    /// </summary>
    Task<bool> TryStartAsync(CheckoutSagaState saga);
}
