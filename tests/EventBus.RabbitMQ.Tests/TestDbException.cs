using System.Data.Common;

namespace EventBus.RabbitMQ.Tests;

/// <summary>
/// A database provider's error: transient like a failover or a dropped connection, or not, like a
/// constraint violation (what <c>NpgsqlException.IsTransient</c> reports).
/// </summary>
internal sealed class TestDbException(string message, bool isTransient) : DbException(message)
{
    public override bool IsTransient => isTransient;
}
