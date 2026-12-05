using Mango.Orchestrators.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Mango.Orchestrators.Repositories;

public class SagaRepository(SagaDbContext dbContext) : ISagaRepository
{
    public async Task<CheckoutSagaState> GetAsync(Guid correlationId)
    {
        return await dbContext.CheckoutSagaStates
            .FirstOrDefaultAsync(s => s.Id == correlationId)
            ?? throw new InvalidOperationException($"Saga not found: {correlationId}");
    }

    public async Task SaveAsync(CheckoutSagaState saga)
    {
        var existing = await dbContext.CheckoutSagaStates
            .FirstOrDefaultAsync(s => s.Id == saga.Id);

        if (existing == null)
        {
            saga.UpdatedDate = DateTime.UtcNow;
            await dbContext.CheckoutSagaStates.AddAsync(saga);
        }
        else
        {
            existing.StatusId = saga.StatusId;
            existing.OrderId = saga.OrderId;
            existing.ContextData = saga.ContextData;
            existing.UpdatedDate = DateTime.UtcNow;
        }

        try
        {
            await dbContext.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // Forget the stale copy, so the caller's next GetAsync reads the row as it is now, and
            // the outbox rows enqueued for this save, so a retry never saves them twice.
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task<CheckoutSagaState?> FindBySourceEventIdAsync(Guid sourceEventId)
    {
        return await dbContext.CheckoutSagaStates
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.SourceEventId == sourceEventId);
    }

    public async Task<bool> TryStartAsync(CheckoutSagaState saga)
    {
        var duplicate = await dbContext.CheckoutSagaStates
            .AsNoTracking()
            .AnyAsync(s => s.SourceEventId == saga.SourceEventId
                || (s.CartId == saga.CartId && !CheckoutSagaState.FailedStatuses.Contains(s.StatusId)));

        if (duplicate)
        {
            // Also drops anything the caller enqueued for this start (its outbox rows).
            dbContext.ChangeTracker.Clear();
            return false;
        }

        saga.UpdatedDate = DateTime.UtcNow;
        await dbContext.CheckoutSagaStates.AddAsync(saga);

        try
        {
            await dbContext.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Another delivery of the same checkout inserted first; the unique indexes refused this row.
            dbContext.ChangeTracker.Clear();
            return false;
        }
    }
}
