namespace Payments.API.Entities;

/// <summary>Stored as an int: append new values, never renumber.</summary>
public enum PaymentStatus
{
    /// <summary>
    /// Claimed, not yet charged. Written and replaced inside one transaction, so a committed row is
    /// never <see cref="Pending"/>.
    /// </summary>
    Pending = 0,
    Succeeded = 1,
    Failed = 2
}
