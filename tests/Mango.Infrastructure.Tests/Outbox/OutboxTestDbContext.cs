using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Mango.Infrastructure.Tests.Outbox;

/// <summary>A minimal service database: one business table and the outbox.</summary>
public sealed class OutboxTestDbContext(DbContextOptions<OutboxTestDbContext> options) : DbContext(options)
{
    public DbSet<TestOrder> Orders => Set<TestOrder>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public static DbContextOptions<OutboxTestDbContext> Options(string databaseName, params IInterceptor[] interceptors)
        => new DbContextOptionsBuilder<OutboxTestDbContext>()
            .UseInMemoryDatabase(databaseName)
            .AddInterceptors(interceptors)
            .Options;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyOutboxConfiguration();
    }
}

public class TestOrder
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;
}

public sealed record OrderPlacedTestEvent(Guid OrderId, string CustomerName) : IntegrationEvent;

/// <summary>A clock the test moves by hand.</summary>
public sealed class TestTimeProvider(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;

    public void Advance(TimeSpan by) => Now += by;
}
