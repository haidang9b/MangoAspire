using ChatAgent.App.Configurations;
using ChatAgent.App.Data;
using ChatAgent.App.Data.Entities;
using ChatAgent.App.Data.Enums;
using ChatAgent.App.Services;
using ChatAgent.App.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Shouldly;
using System.Collections.Concurrent;

namespace ChatAgent.App.Tests.Services;

/// <summary>
/// The embedding backfill pauses while chat is turned off (CHAT-SWITCH-001), and never stores a
/// vector for text the row no longer holds (BUGHUNT-001).
/// </summary>
/// <remarks>
/// The embedding call is the slow part of a pass, and sync events keep arriving while it runs. EF
/// writes only the columns the backfill changed, so without a check a row could end with new text,
/// the old text's vector and <c>EmbeddedAt</c> set - and never be embedded again.
/// </remarks>
public class EmbeddingBackfillServiceTests
{
    private const int Dimensions = 3;

    private readonly DbContextOptions<TestChatAgentDbContext> _dbOptions = new DbContextOptionsBuilder<TestChatAgentDbContext>()
        .UseInMemoryDatabase($"chatagent-{Guid.NewGuid()}")
        .Options;

    private readonly Mock<IEmbeddingService> _embeddings = new();

    /// <summary>Every batch the backfill asked to embed, in order.</summary>
    private readonly ConcurrentQueue<IReadOnlyList<string>> _requests = new();

    private sealed class Harness
    {
        public Mock<IEmbeddingService> Embedding { get; } = new();
        public Mock<IChatAvailability> Availability { get; } = new();
        public Mock<ILogger<EmbeddingBackfillService>> Logger { get; } = new();
        public TestChatAgentDbContext Db { get; } = TestChatAgentDbContext.Create();
        public EmbeddingBackfillService Service { get; }

        public Harness(bool enabled)
        {
            Availability.Setup(x => x.IsEnabledAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => enabled);
            SetEnabled = value => enabled = value;
            Embedding.Setup(x => x.EmbedBatchAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((IReadOnlyList<string> texts, CancellationToken _) =>
                    (IReadOnlyList<ReadOnlyMemory<float>?>?)[.. texts.Select(_ => (ReadOnlyMemory<float>?)new float[Dimensions])]);

            var services = new ServiceCollection()
                .AddSingleton<ChatAgentDbContext>(Db)
                .AddSingleton(Embedding.Object)
                .AddSingleton(Availability.Object)
                .BuildServiceProvider();
            var options = Options.Create(new AIAgentConfiguration
            {
                Embedding = new EmbeddingOptions { DeploymentName = "d", Dimensions = Dimensions }
            });
            Service = new EmbeddingBackfillService(
                services.GetRequiredService<IServiceScopeFactory>(), options, Logger.Object);
        }

        public Action<bool> SetEnabled { get; }

        public async Task QueueAsync()
        {
            Db.VectorDocuments.Add(new VectorDocument
            {
                Id = Guid.NewGuid(),
                SourceType = VectorSourceType.Product,
                SourceId = "p-1",
                Content = "Pho Bo",
                UpdatedAt = DateTime.UtcNow,
            });
            await Db.SaveChangesAsync();
        }

        public void VerifyLogged(string message, Times times) =>
            Logger.Verify(x => x.Log(
                LogLevel.Information, It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((v, _) => v.ToString() == message),
                null, It.IsAny<Func<It.IsAnyType, Exception?, string>>()), times);
    }

    private const string Paused = "Chat is turned off; embedding backfill paused.";
    private const string Resumed = "Chat is back on; embedding backfill resumed.";

    private EmbeddingBackfillService CreateService(ServiceProvider services)
    {
        var configuration = new AIAgentConfiguration
        {
            Embedding = new EmbeddingOptions { DeploymentName = "embeddings", Dimensions = Dimensions },
        };

        return new EmbeddingBackfillService(
            services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(configuration),
            NullLogger<EmbeddingBackfillService>.Instance);
    }

    private ServiceProvider CreateServices()
        => new ServiceCollection()
            .AddScoped<ChatAgentDbContext>(_ => new TestChatAgentDbContext(_dbOptions))
            .AddScoped(_ => _embeddings.Object)
            .AddSingleton(ChatOn())
            .BuildServiceProvider();

    private static IChatAvailability ChatOn()
    {
        var availability = new Mock<IChatAvailability>();
        availability.Setup(x => x.IsEnabledAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        return availability.Object;
    }

    private async Task<string> SeedPendingAsync(string content)
    {
        await using var dbContext = new TestChatAgentDbContext(_dbOptions);
        var sourceId = Guid.NewGuid().ToString();

        dbContext.VectorDocuments.Add(new VectorDocument
        {
            Id = Guid.NewGuid(),
            SourceType = VectorSourceType.Product,
            SourceId = sourceId,
            Content = content,
            UpdatedAt = DateTime.UtcNow.AddMinutes(-1),
        });

        await dbContext.SaveChangesAsync();
        return sourceId;
    }

    private async Task<VectorDocument> LoadAsync()
    {
        await using var dbContext = new TestChatAgentDbContext(_dbOptions);
        return await dbContext.VectorDocuments.AsNoTracking().SingleAsync();
    }

    private static IReadOnlyList<ReadOnlyMemory<float>?>? Vectors(int count)
        => [.. Enumerable.Range(0, count).Select(_ => (ReadOnlyMemory<float>?)new float[Dimensions])];

    /// <summary>Waits for the background loop to reach a state, or gives up after a few seconds.</summary>
    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!await condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }
    }

    [Fact]
    public async Task RunPassAsync_When_ChatDisabled_Then_NoEmbeddingCall()
    {
        var h = new Harness(enabled: false);
        await h.QueueAsync();

        var embedded = await h.Service.RunPassAsync(CancellationToken.None);

        embedded.ShouldBe(0);
        h.Embedding.Verify(x => x.EmbedBatchAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()), Times.Never);
        (await h.Db.VectorDocuments.AllAsync(x => x.EmbeddedAt == null)).ShouldBeTrue();
    }

    [Fact]
    public async Task RunPassAsync_When_ReEnabled_Then_EmbedsQueuedRows()
    {
        var h = new Harness(enabled: false);
        await h.QueueAsync();
        await h.Service.RunPassAsync(CancellationToken.None);

        h.SetEnabled(true);
        var embedded = await h.Service.RunPassAsync(CancellationToken.None);

        embedded.ShouldBe(1);
        (await h.Db.VectorDocuments.AllAsync(x => x.EmbeddedAt != null)).ShouldBeTrue();
        h.VerifyLogged(Paused, Times.Once());
        h.VerifyLogged(Resumed, Times.Once());
    }

    [Fact]
    public async Task RunPassAsync_When_StaysDisabled_Then_LogsPausedOnce()
    {
        var h = new Harness(enabled: false);

        await h.Service.RunPassAsync(CancellationToken.None);
        await h.Service.RunPassAsync(CancellationToken.None);
        await h.Service.RunPassAsync(CancellationToken.None);

        h.VerifyLogged(Paused, Times.Once());
    }

    [Fact]
    public async Task ExecuteAsync_When_ContentChangesWhileEmbedding_Then_TheDocumentStaysQueued()
    {
        // Arrange - a sync update lands while the old text is out being embedded.
        var sourceId = await SeedPendingAsync("Pho Bo - beef noodle soup");
        _embeddings
            .Setup(x => x.EmbedBatchAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .Returns(async (IReadOnlyList<string> texts, CancellationToken _) =>
            {
                _requests.Enqueue(texts);
                if (_requests.Count == 1)
                {
                    await using var handler = new TestChatAgentDbContext(_dbOptions);
                    await new VectorIndexer(handler).UpsertAsync(VectorSourceType.Product, sourceId, "Pho Bo - now with brisket");
                    await handler.SaveChangesAsync();
                }

                return Vectors(texts.Count);
            });
        using var services = CreateServices();
        var service = CreateService(services);

        // Act
        await service.StartAsync(CancellationToken.None);
        await WaitUntilAsync(async () => _requests.Count >= 2 && (await LoadAsync()).EmbeddedAt is not null);
        await service.StopAsync(CancellationToken.None);

        // Assert - the old text's vector was never kept: the row stayed queued, so the next pass
        // embedded the text it actually holds.
        _requests.Select(batch => batch.Single())
            .ShouldBe(["Pho Bo - beef noodle soup", "Pho Bo - now with brisket"]);
        var stored = await LoadAsync();
        stored.Content.ShouldBe("Pho Bo - now with brisket");
        stored.EmbeddedAt.ShouldNotBeNull();
    }

    [Fact]
    public async Task ExecuteAsync_When_NothingChangesWhileEmbedding_Then_TheDocumentIsEmbeddedOnce()
    {
        // Arrange
        await SeedPendingAsync("Pho Bo - beef noodle soup");
        _embeddings
            .Setup(x => x.EmbedBatchAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<string> texts, CancellationToken _) =>
            {
                _requests.Enqueue(texts);
                return Vectors(texts.Count);
            });
        using var services = CreateServices();
        var service = CreateService(services);

        // Act
        await service.StartAsync(CancellationToken.None);
        await WaitUntilAsync(async () => (await LoadAsync()).EmbeddedAt is not null);
        await service.StopAsync(CancellationToken.None);

        // Assert
        (await LoadAsync()).EmbeddedAt.ShouldNotBeNull();
        _requests.Count.ShouldBe(1);
    }
}
