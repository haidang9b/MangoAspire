namespace EventBus.Events;

/// <summary>A replica asks the source to republish the current state of the named data types.</summary>
/// <param name="RequestedBy">The requesting service's name.</param>
/// <param name="DataTypes">The sync names (<c>typeof(TData).Name</c>) of the data types wanted.</param>
public record SyncSnapshotRequestedEvent(string RequestedBy, IReadOnlyList<string> DataTypes) : IntegrationEvent;
