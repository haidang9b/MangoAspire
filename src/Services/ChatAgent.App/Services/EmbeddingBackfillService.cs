using ChatAgent.App.Data;
using ChatAgent.App.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Pgvector;

namespace ChatAgent.App.Services;

/// <summary>
/// Drains the embedding queue — <c>vector_documents</c> rows whose <c>embedded_at</c> is
/// null — in the background.
/// </summary>
/// <remarks>
/// Embedding is deliberately decoupled from the writers. CDC handlers and the knowledge
/// seeder only ever mark a row as needing a vector, so neither a slow Azure OpenAI call nor
/// an outage can dead-letter a CDC message or block startup. Until a row is embedded it
/// remains searchable through the full-text path.
/// </remarks>
public class EmbeddingBackfillService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly EmbeddingOptions _options;
    private readonly ILogger<EmbeddingBackfillService> _logger;

    // Written only by the single ExecuteAsync loop (and tests), so no synchronisation is needed.
    private bool _paused;

    public EmbeddingBackfillService(
        IServiceScopeFactory scopeFactory,
        IOptions<AIAgentConfiguration> options,
        ILogger<EmbeddingBackfillService> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options.Value.Embedding;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.IsConfigured)
        {
            _logger.LogInformation(
                "Embeddings are not configured; retrieval will use full-text search only.");
            return;
        }

        var interval = TimeSpan.FromSeconds(Math.Max(5, _options.BackfillIntervalSeconds));

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // Keep going while work remains, so a large initial ingest is not paced at
                // one batch per interval.
                while (await RunPassAsync(stoppingToken) > 0)
                {
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Embedding backfill pass failed; retrying in {Interval}.", interval);
            }

            try
            {
                await Task.Delay(interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>
    /// One batch, unless an administrator has turned chat off: then nothing is embedded, so no
    /// provider calls are spent, and the queue simply waits. Logs once per on/off transition.
    /// </summary>
    /// <returns>
    /// How many documents were embedded or left queued because their text changed meanwhile, or 0
    /// when paused, the queue is empty or stalled.
    /// </returns>
    internal async Task<int> RunPassAsync(CancellationToken cancellationToken)
    {
        bool enabled;
        using (var scope = _scopeFactory.CreateScope())
        {
            enabled = await scope.ServiceProvider
                .GetRequiredService<IChatAvailability>()
                .IsEnabledAsync(cancellationToken);
        }

        if (!enabled)
        {
            if (!_paused)
            {
                _paused = true;
                _logger.LogInformation("Chat is turned off; embedding backfill paused.");
            }

            return 0;
        }

        if (_paused)
        {
            _paused = false;
            _logger.LogInformation("Chat is back on; embedding backfill resumed.");
        }

        return await ProcessBatchAsync(cancellationToken);
    }

    /// <returns>
    /// How many documents were embedded or left queued because their text changed meanwhile, or 0
    /// when the queue is empty or stalled.
    /// </returns>
    private async Task<int> ProcessBatchAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ChatAgentDbContext>();
        var embeddingService = scope.ServiceProvider.GetRequiredService<IEmbeddingService>();

        var pending = await dbContext.VectorDocuments
            .Where(x => x.EmbeddedAt == null)
            .OrderBy(x => x.UpdatedAt)
            .Take(Math.Max(1, _options.BatchSize))
            .ToListAsync(cancellationToken);

        if (pending.Count == 0)
        {
            return 0;
        }

        var vectors = await embeddingService.EmbedBatchAsync(
            [.. pending.Select(x => x.Content)],
            cancellationToken);

        if (vectors is null)
        {
            // Provider failure — leave the rows queued and let the next pass retry them.
            return 0;
        }

        var embedded = 0;
        for (var i = 0; i < pending.Count; i++)
        {
            var vector = i < vectors.Count ? vectors[i] : null;
            if (vector is null)
            {
                continue;
            }

            if (vector.Value.Length != _options.Dimensions)
            {
                // A dimension mismatch means the deployment does not match the column
                // width; storing it would fail on the HNSW index. Flag loudly instead.
                _logger.LogError(
                    "Embedding for document {DocumentId} has {Actual} dimensions but the column expects {Expected}. Check AIAgent:Embedding:DeploymentName.",
                    pending[i].Id, vector.Value.Length, _options.Dimensions);
                continue;
            }

            pending[i].Embedding = new Vector(vector.Value);
            pending[i].EmbeddedAt = DateTime.UtcNow;
            embedded++;
        }

        if (embedded == 0)
        {
            return 0;
        }

        // The embedding call is slow, and a sync update may have replaced a row's text during it.
        // UpdatedAt is a concurrency token, so such a row fails its UPDATE instead of keeping the old
        // text's vector with EmbeddedAt set, which would never be retried (BUGHUNT-001). It is
        // dropped from the save and stays queued; everything else is saved.
        var changed = 0;
        while (true)
        {
            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
                break;
            }
            catch (DbUpdateConcurrencyException ex) when (ex.Entries.Count > 0)
            {
                foreach (var entry in ex.Entries)
                {
                    entry.State = EntityState.Detached;
                    changed++;
                }
            }
        }

        embedded -= changed;

        if (changed > 0)
        {
            _logger.LogInformation(
                "{Count} knowledge documents changed while being embedded; left queued for their new text.", changed);
        }

        if (embedded > 0)
        {
            _logger.LogInformation("Embedded {Count} knowledge documents.", embedded);
        }

        // A changed row is work waiting now, not after the interval.
        return embedded + changed;
    }
}
