using ChatAgent.App.Data.Entities;
using ChatAgent.App.Data.Enums;
using ChatAgent.App.Services;
using Microsoft.EntityFrameworkCore;
using Shouldly;
using System.Text.Json;

namespace ChatAgent.App.Tests.Services;

public class VectorIndexerTests
{
    private static readonly DateTime IndexedAt = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private const string Content = "Pho Bo\nCategory: Soups\nBeef noodle soup";

    private static readonly object Metadata = new { Name = "Pho Bo", CategoryName = "Soups", Price = 12.5m, ImageUrl = "https://example.com/pho.jpg?w=1&h=2" };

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
}
