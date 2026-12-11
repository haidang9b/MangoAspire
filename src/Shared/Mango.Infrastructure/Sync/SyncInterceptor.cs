using EventBus.Events;
using Mango.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Collections.Concurrent;
using System.Reflection;

namespace Mango.Infrastructure.Sync;

/// <summary>
/// Publishes every tracked change to an <see cref="ISyncSource{TData}"/> in the save that makes it:
/// a delete becomes a soft delete, the revision is bumped, and a <see cref="SyncEvent{TData}"/> with
/// the full state goes to the same context's outbox. A save that fails takes its events with it.
/// </summary>
/// <remarks>
/// Scoped, since it remembers each context's uncommitted events. Register it before
/// <see cref="OutboxInterceptor"/>, which then sees the rows it adds and wakes the relay.
/// </remarks>
public sealed class SyncInterceptor(SyncEpochCache epochCache, TimeProvider timeProvider) : SaveChangesInterceptor
{
    private static readonly MethodInfo CreateEventMethod =
        typeof(SyncInterceptor).GetMethod(nameof(CreateEvent), BindingFlags.NonPublic | BindingFlags.Static)!;

    // Per entity CLR type: builds its SyncEvent<TData>, or null when the type is not a sync source.
    private static readonly ConcurrentDictionary<Type, Func<Guid, object, IntegrationEvent>?> EventFactories = new();

    // The ids of the outbox rows added for each context's save in progress.
    private readonly Dictionary<DbContext, HashSet<Guid>> _pendingEventIds = [];

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Publish(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Publish(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        Forget(eventData.Context);
        return result;
    }

    public override ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        Forget(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData)
        => Discard(eventData.Context);

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        Discard(eventData.Context);
        return Task.CompletedTask;
    }

    // A cancelled save raises these, not SaveChangesFailed.
    public override void SaveChangesCanceled(DbContextEventData eventData)
        => Discard(eventData.Context);

    public override Task SaveChangesCanceledAsync(DbContextEventData eventData, CancellationToken cancellationToken = default)
    {
        Discard(eventData.Context);
        return Task.CompletedTask;
    }

    // EF raises these, not SaveChangesFailed, for a DbUpdateConcurrencyException. An exception thrown
    // by a later interceptor's SavingChanges raises no hook at all, so a handler that saves again
    // after one calls DiscardPendingSyncEvents itself.
    public override InterceptionResult ThrowingConcurrencyException(ConcurrencyExceptionEventData eventData, InterceptionResult result)
    {
        DiscardUnlessSuppressed(eventData.Context, result);
        return result;
    }

    public override ValueTask<InterceptionResult> ThrowingConcurrencyExceptionAsync(
        ConcurrencyExceptionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    {
        DiscardUnlessSuppressed(eventData.Context, result);
        return ValueTask.FromResult(result);
    }

    private void Publish(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        // States must be current before they are read, and the revision bumps and outbox rows added
        // here must be part of this save.
        context.ChangeTracker.DetectChanges();

        var changed = context.ChangeTracker.Entries()
            .Where(e => FindEventFactory(e.Metadata.ClrType) is not null && HasSyncChange(e))
            .ToList();

        if (changed.Count == 0)
        {
            return;
        }

        // Before anything is stamped, so a missing epoch leaves the entries as they were.
        var epoch = epochCache.GetOrLoad(context);

        if (!_pendingEventIds.TryGetValue(context, out var eventIds))
        {
            eventIds = [];
            _pendingEventIds[context] = eventIds;
        }

        foreach (var entry in changed)
        {
            Stamp(entry);

            var @event = FindEventFactory(entry.Metadata.ClrType)!(epoch, entry.Entity);
            OutboxWriter.Add(context, @event, timeProvider);
            eventIds.Add(@event.Id);
        }
    }

    /// <summary>
    /// Whether a sync source's entry publishes: added, deleted, or modified in at least one property
    /// other than the revision.
    /// </summary>
    /// <remarks>
    /// Modified means flagged modified, not compared with the original value: a detached
    /// <c>Update()</c> has no original values, so comparing would drop real changes. An extra event
    /// with the same data is harmless.
    /// </remarks>
    private static bool HasSyncChange(EntityEntry entry) => entry.State switch
    {
        EntityState.Added or EntityState.Deleted => true,
        EntityState.Modified => entry.Properties.Any(p => p.IsModified && p.Metadata.Name != SyncSource.RevisionProperty),
        _ => false,
    };

    /// <summary>An add starts at revision 1; a delete becomes a soft delete; a change bumps the revision.</summary>
    private static void Stamp(EntityEntry entry)
    {
        var revision = entry.Property(SyncSource.RevisionProperty);

        if (entry.State == EntityState.Added)
        {
            revision.CurrentValue = 1L;
            return;
        }

        if (entry.State == EntityState.Deleted)
        {
            entry.State = EntityState.Modified;
            entry.Property(SyncSource.IsDeletedProperty).CurrentValue = true;
        }

        revision.CurrentValue = (long)revision.CurrentValue! + 1;
    }

    private void Forget(DbContext? context)
    {
        if (context is not null)
        {
            _pendingEventIds.Remove(context);
        }
    }

    /// <summary>Detaches the rows added for a failed save, so a later save on the context cannot commit them.</summary>
    private void Discard(DbContext? context)
    {
        if (context is null || !_pendingEventIds.Remove(context, out var eventIds))
        {
            return;
        }

        var pending = context.ChangeTracker.Entries<OutboxMessage>()
            .Where(e => e.State == EntityState.Added && eventIds.Contains(e.Entity.Id))
            .ToList();

        foreach (var entry in pending)
        {
            entry.State = EntityState.Detached;
        }
    }

    // An earlier interceptor that suppresses the conflict lets the save go on, events included.
    private void DiscardUnlessSuppressed(DbContext? context, InterceptionResult result)
    {
        if (!result.IsSuppressed)
        {
            Discard(context);
        }
    }

    private static Func<Guid, object, IntegrationEvent>? FindEventFactory(Type clrType)
        => EventFactories.GetOrAdd(clrType, static type =>
            SyncSource.FindDataType(type) is { } dataType
                ? CreateEventMethod.MakeGenericMethod(dataType).CreateDelegate<Func<Guid, object, IntegrationEvent>>()
                : null);

    private static IntegrationEvent CreateEvent<TData>(Guid epoch, object entity) where TData : class, ISyncData
    {
        var source = (ISyncSource<TData>)entity;

        return new SyncEvent<TData>(epoch, source.Revision, source.IsDeleted, source.ToSyncData());
    }
}
