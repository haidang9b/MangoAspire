using Mango.Infrastructure.Sync;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Text.Json.Serialization;

namespace Mango.Infrastructure.Tests.Sync;

/// <summary>A minimal source database: one synced table, the outbox and the sync epoch.</summary>
public sealed class SyncTestDbContext(DbContextOptions<SyncTestDbContext> options) : DbContext(options)
{
    public DbSet<TestItem> Items => Set<TestItem>();

    public DbSet<TestNote> Notes => Set<TestNote>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public static DbContextOptions<SyncTestDbContext> Options(string databaseName, params IInterceptor[] interceptors)
        => new DbContextOptionsBuilder<SyncTestDbContext>()
            .UseInMemoryDatabase(databaseName)
            .AddInterceptors(interceptors)
            .Options;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // A concurrency token, so a test can make InMemory throw DbUpdateConcurrencyException.
        modelBuilder.Entity<TestItem>().Property(x => x.Name).IsConcurrencyToken();

        modelBuilder.ApplyOutboxConfiguration();
        modelBuilder.ApplySyncSourceConfiguration();
    }
}

/// <summary>A synced entity that is not a product, so the tests prove the framework is generic.</summary>
public class TestItem : ISyncSource<TestItemData>
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public long Revision { get; set; }

    public bool IsDeleted { get; set; }

    public TestItemData ToSyncData() => new(Id, Name);
}

public sealed record TestItemData(Guid Id, string Name) : ISyncData
{
    [JsonIgnore]
    public string SyncKey => Id.ToString();
}

/// <summary>A second synced entity, for tests that need two data types.</summary>
public class TestNote : ISyncSource<TestNoteData>
{
    public Guid Id { get; set; }

    public string Text { get; set; } = string.Empty;

    public long Revision { get; set; }

    public bool IsDeleted { get; set; }

    public TestNoteData ToSyncData() => new(Id, Text);
}

public sealed record TestNoteData(Guid Id, string Text) : ISyncData
{
    [JsonIgnore]
    public string SyncKey => Id.ToString();
}
