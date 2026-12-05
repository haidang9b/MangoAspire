namespace Mango.Infrastructure.Outbox;

/// <summary>Where an outbox row is in its delivery. Stored as an int, so append new values only.</summary>
public enum OutboxMessageState
{
    /// <summary>Committed and waiting to be published, now or after its retry delay.</summary>
    Pending = 0,

    /// <summary>Claimed by a relay that is publishing it. Reclaimed if the claim expires.</summary>
    InProgress = 1,

    /// <summary>The broker confirmed it. Pruned after the retention period.</summary>
    Published = 2,

    /// <summary>Gave up after the maximum number of attempts. Kept for inspection.</summary>
    Failed = 3
}
