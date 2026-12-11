using ChatAgent.App.Data;
using ChatAgent.App.Data.Entities;
using ChatAgent.App.Data.Enums;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ChatAgent.App.Services;

/// <inheritdoc cref="IVectorIndexer"/>
public class VectorIndexer : IVectorIndexer
{
    private readonly ChatAgentDbContext _dbContext;

    public VectorIndexer(ChatAgentDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task UpsertAsync(
        VectorSourceType sourceType,
        string sourceId,
        string content,
        object? metadata = null,
        CancellationToken cancellationToken = default)
    {
        var metadataJson = metadata is null ? null : JsonSerializer.Serialize(metadata);

        var existing = await _dbContext.VectorDocuments
            .FirstOrDefaultAsync(
                x => x.SourceType == sourceType && x.SourceId == sourceId,
                cancellationToken);

        if (existing is null)
        {
            _dbContext.VectorDocuments.Add(new VectorDocument
            {
                Id = Guid.NewGuid(),
                SourceType = sourceType,
                SourceId = sourceId,
                Content = content,
                Metadata = metadataJson,
                Embedding = null,
                EmbeddedAt = null,
                UpdatedAt = DateTime.UtcNow,
            });

            return;
        }

        // An event often repeats text the row already holds: a stock change, or a recreated source
        // re-sending every row. Re-embedding identical text would burn tokens and briefly blank the
        // vector for no benefit, so only invalidate when the embedded text actually moved.
        var contentChanged = !string.Equals(existing.Content, content, StringComparison.Ordinal);

        // Nothing indexed moved (a stock-only product change, say): leave the row alone, UpdatedAt
        // included.
        if (!contentChanged && SameJson(existing.Metadata, metadataJson))
        {
            return;
        }

        existing.Content = content;
        existing.Metadata = metadataJson;
        existing.UpdatedAt = DateTime.UtcNow;

        if (contentChanged)
        {
            existing.Embedding = null;
            existing.EmbeddedAt = null;

            // Written even when the row was read as not yet embedded: the backfill may have stored
            // the old text's vector since, and EF skips a column it sees no change to, which would
            // leave the row marked embedded for good (BUGHUNT-001). The NULLs re-queue it and take
            // the old vector out of semantic search until the next pass embeds the new text.
            var entry = _dbContext.Entry(existing);
            entry.Property(x => x.EmbeddedAt).IsModified = true;
            entry.Property(x => x.Embedding).IsModified = true;
        }
    }

    public async Task RemoveAsync(
        VectorSourceType sourceType,
        string sourceId,
        CancellationToken cancellationToken = default)
    {
        var existing = await _dbContext.VectorDocuments
            .FirstOrDefaultAsync(
                x => x.SourceType == sourceType && x.SourceId == sourceId,
                cancellationToken);

        if (existing is not null)
        {
            _dbContext.VectorDocuments.Remove(existing);
        }
    }

    /// <summary>
    /// Compares as JSON, not as text: Postgres hands <c>jsonb</c> back with its keys reordered, its
    /// spacing changed and its escapes undone, so the stored text never equals what was serialized.
    /// </summary>
    private static bool SameJson(string? stored, string? incoming)
        => stored is null || incoming is null
            ? stored == incoming
            : JsonNode.DeepEquals(JsonNode.Parse(stored), JsonNode.Parse(incoming));
}
