using ChatAgent.App.Data.Entities;
using ChatAgent.App.Data.Enums;
using ChatAgent.App.Services;
using Microsoft.EntityFrameworkCore;
using Pgvector;
using Shouldly;
using System.Text.Json;

namespace ChatAgent.App.Tests.Services;

public class VectorIndexerTests
{
    private static readonly DateTime IndexedAt = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private const string Content = "Pho Bo\nCategory: Soups\nBeef noodle soup";

    private static readonly object Metadata = new { Name = "Pho Bo", CategoryName = "Soups", Price = 12.5m, ImageUrl = "https://example.com/pho.jpg?w=1&h=2" };

    private readonly DbContextOptions<TestChatAgentDbContext> _dbOptions = new DbContextOptionsBuilder<TestChatAgentDbContext>()
        .UseInMemoryDatabase($"chatagent-{Guid.NewGuid()}")
        .Options;

    private static async Task<VectorDocument> SeedAsync(TestChatAgentDbContext dbContext, string? metadata)
    {
        var document = new VectorDocument
        {
            Id = Guid.NewGuid(),
            SourceType = VectorSourceType.Product,
            SourceId = "p-1",
            Content = Content,
            Metadata = metadata,
            EmbeddedAt = IndexedAt,
            UpdatedAt = IndexedAt,
        };
        dbContext.VectorDocuments.Add(document);
        await dbContext.SaveChangesAsync();
        return document;
    }

    [Fact]
    public async Task UpsertAsync_When_ContentAndMetadataUnchanged_Then_RowNotModified()
    {
        // Arrange
        await using var dbContext = TestChatAgentDbContext.Create();
        var document = await SeedAsync(dbContext, JsonSerializer.Serialize(Metadata));

        // Act
        await new VectorIndexer(dbContext).UpsertAsync(VectorSourceType.Product, "p-1", Content, Metadata);

        // Assert
        dbContext.Entry(document).State.ShouldBe(EntityState.Unchanged);
        document.UpdatedAt.ShouldBe(IndexedAt);
        document.EmbeddedAt.ShouldBe(IndexedAt);
    }

    [Fact]
    public async Task UpsertAsync_When_StoredMetadataIsJsonbNormalised_Then_RowNotModified()
    {
        // Arrange - Postgres hands jsonb back reordered, re-spaced and unescaped, so the text never
        // matches what System.Text.Json wrote; the comparison has to be on the JSON itself.
        await using var dbContext = TestChatAgentDbContext.Create();
        var document = await SeedAsync(
            dbContext,
            """{"Name": "Pho Bo", "Price": 12.5, "ImageUrl": "https://example.com/pho.jpg?w=1&h=2", "CategoryName": "Soups"}""");

        // Act
        await new VectorIndexer(dbContext).UpsertAsync(VectorSourceType.Product, "p-1", Content, Metadata);

        // Assert
        dbContext.Entry(document).State.ShouldBe(EntityState.Unchanged);
        document.UpdatedAt.ShouldBe(IndexedAt);
    }

    [Fact]
    public async Task UpsertAsync_When_OnlyMetadataChanges_Then_UpdatesMetadataAndKeepsEmbedding()
    {
        // Arrange
        await using var dbContext = TestChatAgentDbContext.Create();
        var document = await SeedAsync(dbContext, JsonSerializer.Serialize(Metadata));
        var repriced = new { Name = "Pho Bo", CategoryName = "Soups", Price = 13m, ImageUrl = "https://example.com/pho.jpg?w=1&h=2" };

        // Act
        await new VectorIndexer(dbContext).UpsertAsync(VectorSourceType.Product, "p-1", Content, repriced);

        // Assert
        document.Metadata.ShouldBe(JsonSerializer.Serialize(repriced));
        document.UpdatedAt.ShouldBeGreaterThan(IndexedAt);
        document.EmbeddedAt.ShouldBe(IndexedAt);
    }

    [Fact]
    public async Task UpsertAsync_When_ContentChanges_Then_InvalidatesTheEmbedding()
    {
        // Arrange
        await using var dbContext = TestChatAgentDbContext.Create();
        var document = await SeedAsync(dbContext, JsonSerializer.Serialize(Metadata));

        // Act
        await new VectorIndexer(dbContext).UpsertAsync(VectorSourceType.Product, "p-1", "Bun Bo Hue\nCategory: Soups\nSpicy", Metadata);

        // Assert
        document.Content.ShouldBe("Bun Bo Hue\nCategory: Soups\nSpicy");
        document.EmbeddedAt.ShouldBeNull();
        document.UpdatedAt.ShouldBeGreaterThan(IndexedAt);
    }

    [Fact]
    public async Task UpsertAsync_When_TheRowIsEmbeddedAfterItWasRead_Then_ItIsQueuedAgain()
    {
        // Arrange - BUGHUNT-001: the sync handler reads a row that is still waiting for its vector,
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

        await using var handler = new TestChatAgentDbContext(_dbOptions);
        await new VectorIndexer(handler).UpsertAsync(VectorSourceType.Product, sourceId, "Pho Bo - now with brisket");

        await using (var backfill = new TestChatAgentDbContext(_dbOptions))
        {
            var row = await backfill.VectorDocuments.SingleAsync();
            row.Embedding = new Vector(new float[] { 0.1f, 0.2f, 0.3f });
            row.EmbeddedAt = DateTime.UtcNow;
            await backfill.SaveChangesAsync();
        }

        // Act
        await handler.SaveChangesAsync();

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
