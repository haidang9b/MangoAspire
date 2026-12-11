using Mango.Infrastructure.Sync;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client.Exceptions;
using System.Collections.Concurrent;

namespace Mango.Infrastructure.Tests.Sync;

public class SyncSnapshotRequesterTests
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);

    private static readonly DateTimeOffset FirstPeriod = new(2026, 12, 11, 9, 0, 1, TimeSpan.Zero);

    private static readonly DateTimeOffset SecondPeriod = new(2026, 12, 11, 9, 5, 0, TimeSpan.Zero);

    private readonly ManualTimeProvider _clock = new();

    private readonly Mock<IEventBusConsumerStatus> _consumerStatus = new();

    private readonly Mock<IEventBus> _eventBus = new();

    private readonly ConcurrentQueue<SyncSnapshotRequestedEvent> _published = new();

    // What the next publishes throw, in order; once it is empty, every publish throws _failForever if set.
    private readonly ConcurrentQueue<Exception> _failures = new();

    private Exception? _failForever;

    private int _attempts;

    private readonly LevelRecordingLogger _logger = new();

    private DateTimeOffset? _consumingSince;

    public SyncSnapshotRequesterTests()
    {
        _consumerStatus.SetupGet(s => s.ConsumingSince).Returns(() => _consumingSince);

        _eventBus
            .Setup(b => b.PublishAsync(It.IsAny<SyncSnapshotRequestedEvent>(), It.IsAny<CancellationToken>()))
            .Returns((SyncSnapshotRequestedEvent request, CancellationToken _) =>
            {
                Interlocked.Increment(ref _attempts);

                var failure = _failures.TryDequeue(out var next) ? next : _failForever;
                if (failure is not null)
                {
                    return Task.FromException(failure);
                }

                _published.Enqueue(request);
                return Task.CompletedTask;
            });
    }

    [Fact]
    public async Task ExecuteAsync_When_ConsumingStarts_Then_PublishesOneRequest()
    {
        // Arrange
        using var requester = CreateRequester("carts-api", "ProductData", "CatalogTypeData");
        await requester.StartAsync(CancellationToken.None);
        await WaitForPollAsync();
        _published.ShouldBeEmpty();

        // Act
        _consumingSince = FirstPeriod;
        await PollAsync();

        // Assert
        var request = _published.ShouldHaveSingleItem();
        request.RequestedBy.ShouldBe("carts-api");
        request.DataTypes.ShouldBe(["ProductData", "CatalogTypeData"]);

        // Later polls in the same consuming period ask for nothing more.
        await PollAsync();
        await PollAsync();
        await PollAsync();
        _published.Count.ShouldBe(1);

        await StopAsync(requester);
    }

    [Fact]
    public async Task ExecuteAsync_When_ConsumingRestartsAfterReconnect_Then_PublishesAgain()
    {
        // Arrange
        using var requester = CreateRequester("carts-api", "ProductData");
        await requester.StartAsync(CancellationToken.None);
        await WaitForPollAsync();
        _consumingSince = FirstPeriod;
        await PollAsync();

        // Act - the channel closes, then the consumer comes back.
        _consumingSince = null;
        await PollAsync();
        _consumingSince = SecondPeriod;
        await PollAsync();

        // Assert
        _published.Count.ShouldBe(2);
        _published.ShouldAllBe(r => r.RequestedBy == "carts-api" && r.DataTypes.SequenceEqual(new[] { "ProductData" }));

        await StopAsync(requester);
    }

    [Fact]
    public async Task ExecuteAsync_When_Unroutable_Then_RetriesUntilPublished()
    {
        // Arrange - no source has bound its queue for the first seven attempts.
        for (var i = 0; i < 7; i++)
        {
            _failures.Enqueue(new UnroutableEventException(nameof(SyncSnapshotRequestedEvent), "carts.events"));
        }

        using var requester = CreateRequester("carts-api", "ProductData");
        await requester.StartAsync(CancellationToken.None);
        await WaitForPollAsync();

        // Act
        _consumingSince = FirstPeriod;
        _clock.Advance(PollInterval);
        var retryDelays = await RetryUntilPublishedAsync();

        // Assert - 1 s doubling, capped at 30 s.
        retryDelays.ShouldBe([1, 2, 4, 8, 16, 30, 30]);
        _attempts.ShouldBe(8);
        _published.ShouldHaveSingleItem();

        await PollAsync();
        _attempts.ShouldBe(8);

        await StopAsync(requester);
    }

    [Fact]
    public async Task ExecuteAsync_When_BrokerUnreachableUntilStopped_Then_RetriesThenStopsCleanly()
    {
        // Arrange
        _failForever = new BrokerUnreachableException(new IOException("Connection refused"));
        using var requester = CreateRequester("carts-api", "ProductData");
        await requester.StartAsync(CancellationToken.None);
        await WaitForPollAsync();

        // Act
        _consumingSince = FirstPeriod;
        _clock.Advance(PollInterval);
        (await _clock.WaitForTimerAsync()).ShouldBe(TimeSpan.FromSeconds(1));
        _clock.Advance(TimeSpan.FromSeconds(1));
        (await _clock.WaitForTimerAsync()).ShouldBe(TimeSpan.FromSeconds(2));

        // Assert - still retrying when the host stops, which ends it without an error.
        _attempts.ShouldBe(2);
        _published.ShouldBeEmpty();
        await StopAsync(requester);
    }

    [Fact]
    public async Task ExecuteAsync_When_TenAttemptsFail_Then_LogsErrorsFromTheTenthAndKeepsRetrying()
    {
        // Arrange
        _failForever = new BrokerUnreachableException(new IOException("Connection refused"));
        using var requester = CreateRequester("carts-api", "ProductData");
        await requester.StartAsync(CancellationToken.None);
        await WaitForPollAsync();

        // Act - eleven failed attempts, each followed by its retry delay.
        _consumingSince = FirstPeriod;
        _clock.Advance(PollInterval);
        for (var i = 0; i < 11; i++)
        {
            var delay = await _clock.WaitForTimerAsync();
            _clock.Advance(delay);
        }

        await _clock.WaitForTimerAsync();

        // Assert - warnings for the first nine, errors from the tenth, and it is still retrying.
        var levels = _logger.Levels.Where(l => l >= LogLevel.Warning).ToList();
        levels.Count.ShouldBeGreaterThanOrEqualTo(11);
        levels.Take(9).ShouldAllBe(l => l == LogLevel.Warning);
        levels.Skip(9).ShouldAllBe(l => l == LogLevel.Error);
        _attempts.ShouldBeGreaterThanOrEqualTo(11);

        await StopAsync(requester);
    }

    [Fact]
    public void AddSync_When_CalledForTwoDataTypes_Then_RegistersOneRequesterAskingForBoth()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<SyncReplicaTestDbContext>(options => options.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        var builder = new Mock<IEventBusBuilder>();
        builder.SetupGet(b => b.Services).Returns(services);

        // Act
        builder.Object
            .AddSync<TestItemData, TestItemReplica, Guid, TestItemReplicaMapper, SyncReplicaTestDbContext>("source.events")
            .AddSync<TestNoteData, TestNoteReplica, Guid, TestNoteReplicaMapper, SyncReplicaTestDbContext>("source.events");

        // Assert
        services.Count(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(SyncSnapshotRequester)).ShouldBe(1);
        services.ShouldContain(d => d.ServiceType == typeof(TestItemReplicaMapper) && d.Lifetime == ServiceLifetime.Scoped);
        services.ShouldContain(d => d.ServiceType == typeof(TestNoteReplicaMapper) && d.Lifetime == ServiceLifetime.Scoped);

        using var provider = services.BuildServiceProvider(validateScopes: true);
        provider.GetRequiredService<IOptions<SyncSnapshotRequestOptions>>().Value.DataTypes.ShouldBe([nameof(TestItemData), nameof(TestNoteData)]);

        using var scope = provider.CreateScope();
        scope.ServiceProvider.GetRequiredKeyedService<IIntegrationEventHandler>(typeof(SyncEvent<TestItemData>))
            .ShouldBeOfType<SyncEventHandler<TestItemData, TestItemReplica, Guid, TestItemReplicaMapper, SyncReplicaTestDbContext>>();
        scope.ServiceProvider.GetRequiredKeyedService<IIntegrationEventHandler>(typeof(SyncEvent<TestNoteData>))
            .ShouldBeOfType<SyncEventHandler<TestNoteData, TestNoteReplica, Guid, TestNoteReplicaMapper, SyncReplicaTestDbContext>>();
    }

    private SyncSnapshotRequester CreateRequester(string applicationName, params string[] dataTypes)
    {
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(e => e.ApplicationName).Returns(applicationName);

        var options = new SyncSnapshotRequestOptions();
        options.DataTypes.AddRange(dataTypes);

        return new SyncSnapshotRequester(
            _consumerStatus.Object,
            _eventBus.Object,
            Options.Create(options),
            environment.Object,
            _clock,
            _logger);
    }

    /// <summary>Waits until the requester has finished a poll and is waiting for the next one.</summary>
    private async Task WaitForPollAsync() => (await _clock.WaitForTimerAsync()).ShouldBe(PollInterval);

    /// <summary>Lets one poll interval pass, then waits until that poll's work is done.</summary>
    private async Task PollAsync()
    {
        _clock.Advance(PollInterval);
        await WaitForPollAsync();
    }

    /// <summary>
    /// Lets each retry delay pass until the request is published and the requester is back to
    /// polling, and returns the retry delays in seconds. Each timer starts after a publish attempt, so
    /// a timer seen while nothing is published yet is a retry.
    /// </summary>
    private async Task<List<double>> RetryUntilPublishedAsync()
    {
        var delays = new List<double>();

        while (true)
        {
            var delay = await _clock.WaitForTimerAsync();

            if (!_published.IsEmpty)
            {
                delay.ShouldBe(PollInterval);
                return delays;
            }

            delays.Add(delay.TotalSeconds);
            delays.Count.ShouldBeLessThan(20, "the requester never published");
            _clock.Advance(delay);
        }
    }

    private static async Task StopAsync(SyncSnapshotRequester requester)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await requester.StopAsync(timeout.Token);

        requester.ExecuteTask.ShouldNotBeNull().Status.ShouldBe(TaskStatus.RanToCompletion);
    }
}

/// <summary>Records the level of every entry it is given.</summary>
internal sealed class LevelRecordingLogger : ILogger<SyncSnapshotRequester>
{
    private readonly ConcurrentQueue<LogLevel> _levels = new();

    public IReadOnlyCollection<LogLevel> Levels => [.. _levels];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        => _levels.Enqueue(logLevel);
}
