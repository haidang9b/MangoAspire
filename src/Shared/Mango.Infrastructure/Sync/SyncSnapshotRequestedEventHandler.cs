using EventBus.Abstractions;
using EventBus.Events;
using Microsoft.EntityFrameworkCore;

namespace Mango.Infrastructure.Sync;

/// <summary>
/// Answers a <see cref="SyncSnapshotRequestedEvent"/> by publishing the requested data types this
/// context owns, through the outbox. Types it does not own are ignored.
/// </summary>
public sealed class SyncSnapshotRequestedEventHandler<TDbContext>(ISyncSnapshotPublisher<TDbContext> publisher)
    : IIntegrationEventHandler<SyncSnapshotRequestedEvent> where TDbContext : DbContext
{
    public Task HandleAsync(SyncSnapshotRequestedEvent @event, CancellationToken cancellationToken)
        => publisher.PublishAsync(@event.DataTypes, cancellationToken);
}
