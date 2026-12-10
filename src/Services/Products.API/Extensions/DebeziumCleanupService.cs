using Mango.Infrastructure.Sync;
using Microsoft.EntityFrameworkCore;

namespace Products.API.Extensions;

/// <summary>
/// Removes the replication slot and publications that Debezium left behind (REFACTOR-CDC-001), so
/// an orphaned slot does not pin WAL on the server. Runs once at start, after migrations, and is
/// idempotent. It also loads the sync epoch. A failed step is logged and never stops start-up.
/// </summary>
public sealed class DebeziumCleanupService(
    IServiceScopeFactory scopeFactory,
    SyncEpochCache epochCache,
    ILogger<DebeziumCleanupService> logger) : IHostedService
{
    private const string SlotName = "mango_debezium_slot";

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ProductDbContext>();

        try
        {
            await epochCache.EnsureAsync(dbContext, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not load the sync epoch at start-up; it is read on first use instead.");
        }

        if (!dbContext.Database.IsNpgsql())
        {
            return;
        }

        // Read what exists first: ExecuteSqlRaw returns -1 for a SELECT, so it cannot say what was dropped.
        List<string> found;
        try
        {
            found = await dbContext.Database.SqlQueryRaw<string>(
                """
                SELECT 'slot' AS "Value" FROM pg_replication_slots WHERE slot_name = 'mango_debezium_slot'
                UNION ALL
                SELECT 'active' FROM pg_replication_slots WHERE slot_name = 'mango_debezium_slot' AND active_pid IS NOT NULL
                UNION ALL
                SELECT pubname FROM pg_publication WHERE pubname IN ('dbz_publication', 'debezium_publication')
                """).ToListAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Debezium cleanup could not look for the slot and publications; continuing start-up.");
            return;
        }

        if (found.Count == 0)
        {
            return;
        }

        // Each step is separate: insufficient privilege or a busy slot must not block the rest.
        if (found.Contains("active")
            && await TryAsync(
                "terminate the Debezium slot's backend",
                () => dbContext.Database.ExecuteSqlRawAsync(
                    "SELECT pg_terminate_backend(active_pid) FROM pg_replication_slots WHERE slot_name = 'mango_debezium_slot' AND active_pid IS NOT NULL;",
                    cancellationToken)))
        {
            logger.LogInformation("Terminated the backend holding replication slot {Slot}.", SlotName);
        }

        if (found.Contains("slot")
            && await TryAsync(
                "drop the Debezium replication slot",
                () => dbContext.Database.ExecuteSqlRawAsync(
                    "SELECT pg_drop_replication_slot('mango_debezium_slot') WHERE EXISTS (SELECT 1 FROM pg_replication_slots WHERE slot_name = 'mango_debezium_slot');",
                    cancellationToken)))
        {
            logger.LogInformation("Dropped replication slot {Slot}.", SlotName);
        }

        var publications = found.Where(f => f is "dbz_publication" or "debezium_publication").ToList();
        if (publications.Count > 0
            && await TryAsync(
                "drop the Debezium publications",
                () => dbContext.Database.ExecuteSqlRawAsync(
                    "DROP PUBLICATION IF EXISTS dbz_publication; DROP PUBLICATION IF EXISTS debezium_publication;",
                    cancellationToken)))
        {
            logger.LogInformation("Dropped publications {Publications}.", string.Join(", ", publications));
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Runs one cleanup step; <see langword="false"/> (after a Warning) if it failed.</summary>
    private async Task<bool> TryAsync(string what, Func<Task<int>> step)
    {
        try
        {
            await step();
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Debezium cleanup could not {Step}; continuing start-up.", what);
            return false;
        }
    }
}
