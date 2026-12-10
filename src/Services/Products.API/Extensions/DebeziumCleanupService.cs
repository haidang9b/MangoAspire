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

        // Each step is separate: insufficient privilege or a busy slot must not block the rest.
        var terminated = await TryAsync(
            "terminate the Debezium slot's backend",
            () => dbContext.Database.ExecuteSqlRawAsync(
                $"SELECT pg_terminate_backend(active_pid) FROM pg_replication_slots WHERE slot_name = '{SlotName}' AND active_pid IS NOT NULL;",
                cancellationToken));

        var droppedSlot = await TryAsync(
            "drop the Debezium replication slot",
            () => dbContext.Database.ExecuteSqlRawAsync(
                $"SELECT pg_drop_replication_slot('{SlotName}') WHERE EXISTS (SELECT 1 FROM pg_replication_slots WHERE slot_name = '{SlotName}');",
                cancellationToken));

        await TryAsync(
            "drop the Debezium publications",
            () => dbContext.Database.ExecuteSqlRawAsync(
                "DROP PUBLICATION IF EXISTS dbz_publication; DROP PUBLICATION IF EXISTS debezium_publication;",
                cancellationToken));

        if (terminated > 0)
        {
            logger.LogInformation("Terminated the backend holding replication slot {Slot}.", SlotName);
        }

        if (droppedSlot > 0)
        {
            logger.LogInformation("Dropped replication slot {Slot}.", SlotName);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private async Task<int> TryAsync(string what, Func<Task<int>> step)
    {
        try
        {
            return await step();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Debezium cleanup could not {Step}; continuing start-up.", what);
            return 0;
        }
    }
}
