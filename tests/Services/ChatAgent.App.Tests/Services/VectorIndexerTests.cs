using ChatAgent.App.Data.Entities;
using ChatAgent.App.Data.Enums;
using ChatAgent.App.Services;
using Microsoft.EntityFrameworkCore;
using Pgvector;
using Shouldly;

namespace ChatAgent.App.Tests.Services;

public class VectorIndexerTests
{
    private readonly DbContextOptions<TestChatAgentDbContext> _dbOptions = new DbContextOptionsBuilder<TestChatAgentDbContext>()
        .UseInMemoryDatabase($"chatagent-{Guid.NewGuid()}")
        .Options;

    [Fact]
    public async Task UpsertAsync_When_TheRowIsEmbeddedAfterItWasRead_Then_ItIsQueuedAgain()
    {
        // Arrange - BUGHUNT-001: the CDC handler reads a row that is still waiting for its vector,
        // and the backfill embeds the old text and commits before the handler saves.
        var sourceId = Guid.NewGuid().ToString();
        await using (var seed = new TestChatAgentDbContext(_dbOptions))
        {
            seed.VectorDocuments.Add(new VectorDocument
            {
                Id = Guid.NewGuid(),
                SourceType = VectorSourceType.Product,
                SourceId = sourceId,
                Content = "Pho Bo - beef noodle soup",
                UpdatedAt = DateTime.UtcNow.AddMinutes(-1),
            });
            await seed.SaveChangesAsync();
        }

        await using var cdc = new TestChatAgentDbContext(_dbOptions);
        await new VectorIndexer(cdc).UpsertAsync(VectorSourceType.Product, sourceId, "Pho Bo - now with brisket");

        await using (var backfill = new TestChatAgentDbContext(_dbOptions))
        {
            var row = await backfill.VectorDocuments.SingleAsync();
            row.Embedding = new Vector(new float[] { 0.1f, 0.2f, 0.3f });
            row.EmbeddedAt = DateTime.UtcNow;
            await backfill.SaveChangesAsync();
        }

        // Act
        await cdc.SaveChangesAsync();

        // Assert - the handler read both as null, but it must still write the nulls: without the
        // EmbeddedAt the row keeps the old text's vector for good, and without the Embedding that
        // vector stays searchable until the next pass replaces it.
        await using var check = new TestChatAgentDbContext(_dbOptions);
        var stored = await check.VectorDocuments.AsNoTracking().SingleAsync();
        stored.Content.ShouldBe("Pho Bo - now with brisket");
        stored.EmbeddedAt.ShouldBeNull();
        stored.Embedding.ShouldBeNull();
    }
}
