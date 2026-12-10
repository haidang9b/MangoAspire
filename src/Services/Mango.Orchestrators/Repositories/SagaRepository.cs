using Mango.Infrastructure.Outbox;
using Mango.Orchestrators.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Npgsql;

namespace Mango.Orchestrators.Repositories;

public class SagaRepository(SagaDbContext dbContext) : ISagaRepository
{
    public async Task<CheckoutSagaState> GetAsync(Guid correlationId, CancellationToken cancellationToken)
    {
        return await dbContext.CheckoutSagaStates
            .FirstOrDefaultAsync(s => s.Id == correlationId, cancellationToken)
            ?? throw new InvalidOperationException($"Saga not found: {correlationId}");
    }

    public async Task SaveAsync(CheckoutSagaState saga, CancellationToken cancellationToken)
    {
        // Sagas are created only by TryStartAsync; this saves a transition of a loaded saga. The
        // orchestrator passes the instance GetAsync tracked, which FindAsync returns without a query
        // (a query would not refresh it either, so the xmin checked is still the one GetAsync read);
        // only an untracked copy is read from the database.
        var existing = await dbContext.CheckoutSagaStates.FindAsync([saga.Id], cancellationToken)
            ?? throw new InvalidOperationException($"Saga not found: {saga.Id}");

        existing.StatusId = saga.StatusId;
        existing.OrderId = saga.OrderId;
        existing.ContextData = saga.ContextData;
        existing.UpdatedDate = DateTime.UtcNow;

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Forget the stale copy, so the caller's next GetAsync reads the row as it is now, and
            // the outbox rows enqueued for this save, so a retry never saves them twice.
            dbContext.ChangeTracker.Clear();
            throw;
        }
        catch (DbUpdateException ex) when (IsUniqueViolationOn(ex, [OutboxPrimaryKeyName(dbContext.Model)]))
        {
            // A concurrent delivery of the same step committed first, outbox row included: this
            // save's command has the same deterministic Id. That is a lost race, like a stale xmin.
            // Any other unique violation is an integrity error and propagates unchanged.
            dbContext.ChangeTracker.Clear();
            throw new DbUpdateConcurrencyException(
                $"Saga {saga.Id}: a concurrent update committed the same step first.", ex);
        }
    }

    public async Task<CheckoutSagaState?> FindBySourceEventIdAsync(Guid sourceEventId, CancellationToken cancellationToken)
    {
        return await dbContext.CheckoutSagaStates
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.SourceEventId == sourceEventId, cancellationToken);
    }

    public async Task<bool> TryStartAsync(CheckoutSagaState saga, CancellationToken cancellationToken)
    {
        var duplicate = await dbContext.CheckoutSagaStates
            .AsNoTracking()
            .AnyAsync(s => s.SourceEventId == saga.SourceEventId
                || (s.CartId == saga.CartId && !CheckoutSagaState.FailedStatuses.Contains(s.StatusId)), cancellationToken);

        if (duplicate)
        {
            // Also drops anything the caller enqueued for this start (its outbox rows).
            dbContext.ChangeTracker.Clear();
            return false;
        }

        saga.UpdatedDate = DateTime.UtcNow;
        await dbContext.CheckoutSagaStates.AddAsync(saga, cancellationToken);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException ex) when (IsUniqueViolationOn(ex, SagaUniqueIndexNames(dbContext.Model)))
        {
            // Another delivery of the same checkout inserted first; the saga's unique indexes refused
            // this row. Any other unique violation (the saga or outbox primary key) propagates.
            dbContext.ChangeTracker.Clear();
            return false;
        }
    }

    public async Task<IReadOnlyList<Guid>> FindStuckAsync(DateTime stuckSince, int max, CancellationToken cancellationToken = default)
    {
        return await dbContext.CheckoutSagaStates
            .AsNoTracking()
            .Where(s => CheckoutSagaState.TimeoutStatuses.Contains(s.StatusId) && s.UpdatedDate < stuckSince)
            .OrderBy(s => s.UpdatedDate)
            .Select(s => s.Id)
            .Take(max)
            .ToListAsync(cancellationToken);
    }

    public async Task<OutboxMessageState?> FindCommandStateAsync(Guid commandId, CancellationToken cancellationToken)
    {
        return await dbContext.Set<OutboxMessage>()
            .AsNoTracking()
            .Where(m => m.Id == commandId)
            .Select(m => (OutboxMessageState?)m.State)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<UnsentCommandResult> DiscardUnsentCommandAsync(Guid commandId, CancellationToken cancellationToken)
    {
        var row = await dbContext.Set<OutboxMessage>().FirstOrDefaultAsync(m => m.Id == commandId, cancellationToken);

        switch (row?.State)
        {
            case OutboxMessageState.Pending or OutboxMessageState.Failed:
                // Deleted by the caller's SaveAsync, in the same transaction as the compensation.
                dbContext.Remove(row);
                return row.Attempts > 0
                    ? new UnsentCommandResult(UnsentCommand.DiscardedAfterAttempts, row.Attempts, row.LastError)
                    : new UnsentCommandResult(UnsentCommand.Discarded);
            case OutboxMessageState.InProgress:
                return new UnsentCommandResult(UnsentCommand.BeingPublished, row.Attempts, row.LastError);
            default:
                return new UnsentCommandResult(UnsentCommand.AlreadySent);
        }
    }

    /// <summary>The outbox's primary key constraint, as PostgreSQL names it in a unique violation.</summary>
    internal static string? OutboxPrimaryKeyName(IModel model)
        => model.FindEntityType(typeof(OutboxMessage))?.FindPrimaryKey()?.GetName();

    /// <summary>The unique indexes that refuse a duplicate saga: one per source event, one per active cart.</summary>
    internal static IReadOnlyList<string?> SagaUniqueIndexNames(IModel model)
        => model.FindEntityType(typeof(CheckoutSagaState))?.GetIndexes()
            .Where(index => index.IsUnique)
            .Select(index => index.GetDatabaseName())
            .ToList() ?? [];

    private static bool IsUniqueViolationOn(DbUpdateException ex, IReadOnlyCollection<string?> constraintNames)
        => ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: { } name }
            && constraintNames.Contains(name);
}
