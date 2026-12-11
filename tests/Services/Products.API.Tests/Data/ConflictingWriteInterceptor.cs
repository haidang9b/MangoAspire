using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Products.API.Tests.Data;

/// <summary>
/// Simulates another transaction committing a write to the same rows between a handler's read and
/// its save. For each of the first <c>conflicts</c> saves it runs <c>competingWrite</c> (against a
/// separate context on the same in-memory store) and then fails the save with
/// <see cref="DbUpdateConcurrencyException"/>, as Npgsql does when the <c>xmin</c> check matches no
/// row. EF InMemory never changes <c>xmin</c>, so it cannot raise the conflict by itself.
/// Only saves that update or delete a product or setting count: an outbox-only save (an INSERT) carries no
/// <c>xmin</c> check, so it cannot conflict.
/// </summary>
internal sealed class ConflictingWriteInterceptor(int conflicts, Func<Task>? competingWrite = null) : SaveChangesInterceptor
{
    public int ConflictsRaised { get; private set; }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        var writesRow = eventData.Context?.ChangeTracker.Entries()
            .Any(e => e.Entity is Product or Setting && e.State is EntityState.Modified or EntityState.Deleted) ?? false;

        if (!writesRow || ConflictsRaised >= conflicts)
        {
            return result;
        }

        ConflictsRaised++;

        if (competingWrite is not null)
        {
            await competingWrite();
        }

        throw new DbUpdateConcurrencyException("Simulated: the row changed after it was read.");
    }
}
