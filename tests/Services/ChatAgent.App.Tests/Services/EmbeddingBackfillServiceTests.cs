using ChatAgent.App.Configurations;
using ChatAgent.App.Data;
using ChatAgent.App.Data.Entities;
using ChatAgent.App.Data.Enums;
using ChatAgent.App.Services;
using ChatAgent.App.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Shouldly;

namespace ChatAgent.App.Tests.Services;

public class EmbeddingBackfillServiceTests
{
    private const int Dimensions = 3;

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
}
