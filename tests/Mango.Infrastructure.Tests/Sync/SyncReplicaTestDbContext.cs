using Mango.Infrastructure.Sync;

namespace Mango.Infrastructure.Tests.Sync;

/// <summary>A minimal consumer database: replicas of the test source's two synced types.</summary>
public sealed class SyncReplicaTestDbContext(DbContextOptions<SyncReplicaTestDbContext> options) : DbContext(options)
{
    public DbSet<TestItemReplica> Items => Set<TestItemReplica>();

    public DbSet<TestNoteReplica> Notes => Set<TestNoteReplica>();

    public static DbContextOptions<SyncReplicaTestDbContext> Options(string databaseName)
        => new DbContextOptionsBuilder<SyncReplicaTestDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Reads hide tombstones, as in ChatAgent, so the handler must look past the filter.
        modelBuilder.Entity<TestItemReplica>().HasQueryFilter(r => !r.IsDeleted);
    }
}

/// <summary>A consumer's copy of <see cref="TestItem"/>.</summary>
public class TestItemReplica : ISyncReplica<Guid>
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public Guid? SourceEpoch { get; set; }

    public long? SourceRevision { get; set; }

    public bool IsDeleted { get; set; }
}

/// <summary>A consumer's copy of <see cref="TestNote"/>, for tests that need two data types.</summary>
public class TestNoteReplica : ISyncReplica<Guid>
{
    public Guid Id { get; set; }

    public string Text { get; set; } = string.Empty;

    public Guid? SourceEpoch { get; set; }

    public long? SourceRevision { get; set; }

    public bool IsDeleted { get; set; }
}
