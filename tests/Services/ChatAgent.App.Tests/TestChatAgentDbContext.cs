using ChatAgent.App.Data;
using ChatAgent.App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Pgvector;

namespace ChatAgent.App.Tests;

/// <summary>
/// The production context for use with the in-memory provider.
/// </summary>
/// <remarks>
/// pgvector's <c>Vector</c> and Postgres' <c>tsvector</c> have no in-memory equivalent. The
/// vector is stored as its text form, so tests can see whether a row holds one (BUGHUNT-001);
/// the <c>tsvector</c> is ignored. Retrieval itself depends on those columns and is verified
/// against a real database.
/// </remarks>
public class TestChatAgentDbContext : ChatAgentDbContext
{
    public TestChatAgentDbContext(DbContextOptions<TestChatAgentDbContext> options) : base(options)
    {
    }

    public static TestChatAgentDbContext Create()
    {
        var options = new DbContextOptionsBuilder<TestChatAgentDbContext>()
            .UseInMemoryDatabase($"chatagent-{Guid.NewGuid()}")
            .Options;

        return new TestChatAgentDbContext(options);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<VectorDocument>(builder =>
        {
            builder.Property(x => x.Embedding).HasConversion(v => v!.ToString(), s => new Vector(s));
            builder.Ignore(x => x.SearchVector);
        });
    }
}
