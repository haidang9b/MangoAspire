using OpenTelemetry;
using OpenTelemetry.Context.Propagation;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;
using System.Diagnostics;

namespace EventBus.RabbitMQ.Tests;

public sealed class RabbitMQEventBusPublishTests : IDisposable
{
    private readonly RecordingLogger<RabbitMQEventBus> _logger = new();
    private readonly Mock<IConnection> _connection = new();
    private readonly Mock<IChannel> _channel = new();
    private readonly List<CreateChannelOptions?> _channelOptions = [];
    private readonly ServiceProvider _provider;

    public RabbitMQEventBusPublishTests()
    {
        _channel.SetupGet(c => c.IsOpen).Returns(true);
        _connection
            .Setup(c => c.CreateChannelAsync(It.IsAny<CreateChannelOptions?>(), It.IsAny<CancellationToken>()))
            .Callback<CreateChannelOptions?, CancellationToken>((options, _) => _channelOptions.Add(options))
            .ReturnsAsync(_channel.Object);

        var services = new ServiceCollection();
        services.AddSingleton(_connection.Object);
        _provider = services.BuildServiceProvider();
    }

    public void Dispose() => _provider.Dispose();

    [Fact]
    public async Task PublishAsync_When_ChannelCreated_Then_EnablesPublisherConfirmations()
    {
        // Arrange
        using var bus = CreateBus();

        // Act
        await bus.PublishAsync(new StockReservedTestEvent(Guid.NewGuid()));

        // Assert
        var options = _channelOptions.ShouldHaveSingleItem();
        options.ShouldNotBeNull();
        options.PublisherConfirmationsEnabled.ShouldBeTrue();
        options.PublisherConfirmationTrackingEnabled.ShouldBeTrue();
        _channel.Verify(c => c.BasicPublishAsync(
            "mango", nameof(StockReservedTestEvent), true, It.IsAny<BasicProperties>(),
            It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task PublishAsync_When_RetryCountIsZero_Then_TriesOnceAndThrows()
    {
        // Arrange - 0 passes validation, but Polly refuses a retry strategy with no retries, so the
        // bus could not even be created.
        SetupPublish().ThrowsAsync(new PublishException(publishSequenceNumber: 1, isReturn: false));
        using var bus = CreateBus(retryCount: 0);

        // Act & Assert
        await Should.ThrowAsync<PublishException>(() => bus.PublishAsync(new StockReservedTestEvent(Guid.NewGuid())));
        VerifyPublishAttempts(Times.Once());
    }

    [Fact]
    public async Task PublishAsync_When_BrokerNacksEveryAttempt_Then_RetriesAndThrows()
    {
        // Arrange - the outbox treats an exception as "not delivered" and keeps the row Pending.
        SetupPublish().ThrowsAsync(new PublishException(publishSequenceNumber: 1, isReturn: false));
        using var bus = CreateBus();

        // Act & Assert
        await Should.ThrowAsync<PublishException>(() => bus.PublishAsync(new StockReservedTestEvent(Guid.NewGuid())));
        VerifyPublishAttempts(Times.Exactly(2));
        _channelOptions.Count.ShouldBe(2); // the failed channel is replaced before the retry
        // Disposed asynchronously: the sync Dispose blocked a thread-pool thread on the abort.
        _channel.Verify(c => c.DisposeAsync(), Times.Exactly(2));
        _channel.Verify(c => c.Dispose(), Times.Never);
    }

    [Fact]
    public async Task PublishAsync_When_FirstAttemptFails_Then_RetriesAndSucceeds()
    {
        // Arrange - before ExecuteAsync replaced Execute, this first failure surfaced without a retry.
        _channel.SetupSequence(c => c.BasicPublishAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<BasicProperties>(),
                It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new PublishException(publishSequenceNumber: 1, isReturn: false))
            .Returns(ValueTask.CompletedTask);
        using var bus = CreateBus();

        // Act
        await bus.PublishAsync(new StockReservedTestEvent(Guid.NewGuid()));

        // Assert
        VerifyPublishAttempts(Times.Exactly(2));
    }

    [Fact]
    public async Task PublishAsync_When_NoQueueBound_Then_ThrowsWithoutRetryingSoTheOutboxRetries()
    {
        // Arrange - a basic.return: the consumer has not bound its queue on this broker yet. This
        // used to count as published, which silently dropped e.g. CartCheckedOutEvent.
        SetupPublish().ThrowsAsync(new PublishException(publishSequenceNumber: 1, isReturn: true));
        using var bus = CreateBus();

        // Act & Assert
        var ex = await Should.ThrowAsync<UnroutableEventException>(() => bus.PublishAsync(new StockReservedTestEvent(Guid.NewGuid())));
        ex.EventName.ShouldBe(nameof(StockReservedTestEvent));
        VerifyPublishAttempts(Times.Once());
        _channelOptions.Count.ShouldBe(1); // the channel survives a return
    }

    [Fact]
    public async Task PublishAsync_When_NoQueueBoundForAnEventWithoutSubscribers_Then_CountsAsPublished()
    {
        // Arrange - listed in EventBus:UnroutableEvents, like OrderCancelledEvent in Orders.API.
        SetupPublish().ThrowsAsync(new PublishException(publishSequenceNumber: 1, isReturn: true));
        using var bus = CreateBus(unroutableEvents: [nameof(StockReservedTestEvent)]);

        // Act
        await bus.PublishAsync(new StockReservedTestEvent(Guid.NewGuid()));

        // Assert
        VerifyPublishAttempts(Times.Once());
    }

    [Fact]
    public async Task PublishAsync_When_ConfirmNeverArrives_Then_RetriesEachAttemptAfterTheTimeout()
    {
        // Arrange - e.g. a broker resource alarm. Without the per-attempt timeout this hung forever
        // while holding the publish semaphore.
        SetupPublish().Returns<string, string, bool, BasicProperties, ReadOnlyMemory<byte>, CancellationToken>(
            (_, _, _, _, _, token) => new ValueTask(Task.Delay(Timeout.Infinite, token)));
        using var bus = CreateBus(attemptTimeout: TimeSpan.FromMilliseconds(100));

        // Act & Assert
        await Should.ThrowAsync<TimeoutException>(
            () => bus.PublishAsync(new StockReservedTestEvent(Guid.NewGuid())).WaitAsync(TimeSpan.FromSeconds(10)));
        VerifyPublishAttempts(Times.Exactly(2));
    }

    [Fact]
    public async Task PublishAsync_When_WaitingForAnotherPublish_Then_TheWaitDoesNotCountAgainstTheAttemptTimeout()
    {
        // Arrange - the first publish holds the channel for 1.5 s; each attempt may take 200 ms.
        // When the semaphore wait counted, the second publish timed out twice while waiting and failed.
        var calls = 0;
        SetupPublish().Returns<string, string, bool, BasicProperties, ReadOnlyMemory<byte>, CancellationToken>(
            (_, _, _, _, _, _) => Interlocked.Increment(ref calls) == 1
                ? new ValueTask(Task.Delay(TimeSpan.FromMilliseconds(1500)))
                : ValueTask.CompletedTask);
        using var bus = CreateBus(attemptTimeout: TimeSpan.FromMilliseconds(200));

        // Act
        var first = bus.PublishAsync(new StockReservedTestEvent(Guid.NewGuid()));
        await Task.Delay(50);
        var second = bus.PublishAsync(new StockReservedTestEvent(Guid.NewGuid()));

        // Assert
        await Should.NotThrowAsync(() => Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(10)));
        VerifyPublishAttempts(Times.Exactly(2));
    }

    [Fact]
    public async Task PublishAsync_When_CallerCancels_Then_StopsWaitingForTheBroker()
    {
        // Arrange - the outbox relay passes its stopping token and its own publish timeout.
        SetupPublish().Returns<string, string, bool, BasicProperties, ReadOnlyMemory<byte>, CancellationToken>(
            (_, _, _, _, _, token) => new ValueTask(Task.Delay(Timeout.Infinite, token)));
        using var bus = CreateBus();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        // Act & Assert
        await Should.ThrowAsync<OperationCanceledException>(
            () => bus.PublishAsync(new StockReservedTestEvent(Guid.NewGuid()), cancellation.Token).WaitAsync(TimeSpan.FromSeconds(10)));
        VerifyPublishAttempts(Times.Once());
    }

    [Fact]
    public async Task PublishAsync_When_AnActivityIsCurrent_Then_PublishesAProducerChildAndInjectsItsTraceIntoTheHeaders()
    {
        // Arrange - BUG-TRACE-001: the outbox relay's span is current here, and the consumer continues
        // whatever trace the traceparent header names. Unit tests build no OpenTelemetry SDK, so
        // install the propagator its static constructor sets in every service.
        Sdk.SetDefaultTextMapPropagator(new CompositeTextMapPropagator([new TraceContextPropagator(), new BaggagePropagator()]));
        BasicProperties? sent = null;
        SetupPublish()
            .Callback<string, string, bool, BasicProperties, ReadOnlyMemory<byte>, CancellationToken>(
                (_, _, _, properties, _, _) => sent = properties)
            .Returns(ValueTask.CompletedTask);
        List<Activity> spans = [];
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == RabbitMQTelemetry.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                lock (spans)
                {
                    spans.Add(activity);
                }
            }
        };
        ActivitySource.AddActivityListener(listener);
        using var bus = CreateBus();
        using var relay = new Activity(nameof(StockReservedTestEvent) + " outbox relay").SetIdFormat(ActivityIdFormat.W3C);
        relay.ActivityTraceFlags = ActivityTraceFlags.Recorded;
        relay.Start();

        // Act
        await bus.PublishAsync(new StockReservedTestEvent(Guid.NewGuid()));

        // Assert - listeners are process-wide, so only this trace's spans count.
        Activity publish;
        lock (spans)
        {
            publish = spans.Where(s => s.TraceId == relay.TraceId).ShouldHaveSingleItem();
        }

        publish.OperationName.ShouldBe(nameof(StockReservedTestEvent) + " publish");
        publish.Kind.ShouldBe(ActivityKind.Producer);
        publish.ParentSpanId.ShouldBe(relay.SpanId);
        sent.ShouldNotBeNull();
        sent.Headers.ShouldNotBeNull();
        // The flags byte also carries W3C level 2's random-trace-id bit on .NET 11: compare fields.
        var injected = ActivityContext.Parse(sent.Headers["traceparent"].ShouldBeOfType<string>(), null);
        injected.TraceId.ShouldBe(relay.TraceId);
        injected.SpanId.ShouldBe(publish.SpanId);
        injected.TraceFlags.HasFlag(ActivityTraceFlags.Recorded).ShouldBeTrue();
    }

    private void VerifyPublishAttempts(Times times)
        => _channel.Verify(c => c.BasicPublishAsync(
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<BasicProperties>(),
            It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()), times);

    private Moq.Language.Flow.ISetup<IChannel, ValueTask> SetupPublish()
        => _channel.Setup(c => c.BasicPublishAsync(
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<BasicProperties>(),
            It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()));

    private RabbitMQEventBus CreateBus(List<string>? unroutableEvents = null, TimeSpan? attemptTimeout = null, int retryCount = 1) => new(
        _logger,
        _provider,
        Options.Create(new EventBusOptions
        {
            SubscriptionClientName = "publish-tests",
            DomainName = "mango",
            RetryCount = retryCount,
            PublishAttemptTimeout = attemptTimeout ?? TimeSpan.FromSeconds(30),
            UnroutableEvents = unroutableEvents ?? []
        }),
        Options.Create(new EventBusSubscriptionInfo()),
        Options.Create(new RabbitMQInfo()),
        new RabbitMQTelemetry());
}

public sealed record StockReservedTestEvent(Guid CorrelationId) : IntegrationEvent;
