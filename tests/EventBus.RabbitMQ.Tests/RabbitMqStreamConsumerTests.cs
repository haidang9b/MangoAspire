using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;
using System.Text;
using System.Text.Json;

namespace EventBus.RabbitMQ.Tests;

/// <summary>
/// REFACTOR-CONFIG-001: the stream consumer passes its stopping token to the handler, and a record
/// the shutdown interrupts is neither dead-lettered nor checkpointed, so the next start reads it again.
/// Any other failure, a handler's own timeout included, is retried and then dead-lettered as before.
/// </summary>
public sealed class RabbitMqStreamConsumerTests : IDisposable
{
    private const string StreamName = "test.stream";

    private readonly Mock<IIntegrationEventHandler> _handler = new();
    private readonly Mock<ICdcOffsetStore> _offsetStore = new();
    private readonly Mock<IChannel> _channel = new();
    private readonly TaskCompletionSource<IAsyncBasicConsumer> _consumer = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Queue<Exception> _consumeFailures = new(); // basic.consume throws these first, in order
    private readonly RecordingLogger<RabbitMqStreamConsumer> _logger = new();
    private readonly ServiceProvider _provider;
    private RabbitMqStreamConsumer? _streamConsumer;

    public RabbitMqStreamConsumerTests()
    {
        var connection = new Mock<IConnection>();
        connection.SetupGet(c => c.IsOpen).Returns(true);
        connection.Setup(c => c.CreateChannelAsync(It.IsAny<CreateChannelOptions?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(_channel.Object);
        _channel.SetupGet(c => c.IsOpen).Returns(true);

        // The broker answers basic.consume with consume-ok, which marks the consumer as running.
        _channel.Setup(c => c.BasicConsumeAsync(StreamName, false, It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<bool>(),
                It.IsAny<IDictionary<string, object?>?>(), It.IsAny<IAsyncBasicConsumer>(), It.IsAny<CancellationToken>()))
            .Returns(async (string _, bool _, string _, bool _, bool _, IDictionary<string, object?>? _, IAsyncBasicConsumer consumer, CancellationToken _) =>
            {
                if (_consumeFailures.TryDequeue(out var failure))
                {
                    throw failure;
                }

                await consumer.HandleBasicConsumeOkAsync("consumer-tag");
                _consumer.TrySetResult(consumer);
                return "consumer-tag";
            });
        _offsetStore.Setup(s => s.GetAsync(StreamName, It.IsAny<CancellationToken>())).ReturnsAsync((long?)null);

        var services = new ServiceCollection();
        services.AddSingleton(connection.Object);
        services.AddSingleton(_offsetStore.Object);
        services.AddKeyedTransient<IIntegrationEventHandler>(typeof(StreamTestEvent), (_, _) => _handler.Object);
        _provider = services.BuildServiceProvider();
    }

    public void Dispose()
    {
        _streamConsumer?.Dispose();
        _provider.Dispose();
    }

    [Fact]
    public async Task ProcessDelivery_When_ARecordArrives_Then_TheHandlerGetsTheStoppingToken()
    {
        // Arrange
        CancellationToken received = default;
        _handler.Setup(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()))
            .Callback<IntegrationEvent, CancellationToken>((_, token) => received = token)
            .Returns(Task.CompletedTask);
        var streamConsumer = CreateStreamConsumer();
        var consumer = await StartAsync(streamConsumer);

        // Act
        await DeliverAsync(consumer, offset: 5);
        await streamConsumer.StopAsync(CancellationToken.None);

        // Assert
        received.CanBeCanceled.ShouldBeTrue();
        received.IsCancellationRequested.ShouldBeTrue();
        _offsetStore.Verify(s => s.SaveAsync(StreamName, 5, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ProcessDelivery_When_StoppedWhileHandling_Then_NeitherDeadLettersNorCheckpointsTheRecord()
    {
        // Arrange
        Task? stopping = null;
        var streamConsumer = CreateStreamConsumer();
        _handler.Setup(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()))
            .Returns((IntegrationEvent _, CancellationToken token) =>
            {
                stopping = streamConsumer.StopAsync(CancellationToken.None);
                token.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            });
        var consumer = await StartAsync(streamConsumer);

        // Act
        await DeliverAsync(consumer, offset: 5);
        await stopping!;

        // Assert - nothing advanced past offset 5, so the next start resumes before it.
        _handler.Verify(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()), Times.Once);
        VerifyNotDeadLetteredAckedOrCheckpointed();
    }

    [Fact]
    public async Task ProcessDelivery_When_TheHandlerTimesOutOnItsOwn_Then_RetriesThenDeadLettersAcksAndCheckpoints()
    {
        // Arrange - a cancellation that is not the shutdown (an HTTP timeout, say) is an ordinary
        // failure: retried HandlerRetryCount times, then dead-lettered so the reader can advance.
        _handler.Setup(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TaskCanceledException("HTTP timeout"));
        var streamConsumer = CreateStreamConsumer(handlerRetryCount: 1);
        var consumer = await StartAsync(streamConsumer);

        // Act
        await DeliverAsync(consumer, offset: 5);

        // Assert
        _handler.Verify(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        _channel.Verify(c => c.BasicPublishAsync("mango.dlx", nameof(StreamTestEvent), false,
            It.IsAny<BasicProperties>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()), Times.Once);
        _channel.Verify(c => c.BasicAckAsync(1, false, It.IsAny<CancellationToken>()), Times.Once);
        _offsetStore.Verify(s => s.SaveAsync(StreamName, 5, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ProcessDelivery_When_StoppedDuringTheRetryDelay_Then_DoesNotDeadLetter()
    {
        // Arrange - the first attempt fails on its own; the service stops while the retry waits (1 s).
        Task? stopping = null;
        var streamConsumer = CreateStreamConsumer(handlerRetryCount: 1);
        _handler.Setup(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                stopping = Task.Run(async () =>
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(100));
                    await streamConsumer.StopAsync(CancellationToken.None);
                });
                throw new TaskCanceledException("HTTP timeout");
            });
        var consumer = await StartAsync(streamConsumer);

        // Act
        await DeliverAsync(consumer, offset: 5);
        await stopping!;

        // Assert - the stop ended the wait: no second attempt, and the record is read again next start.
        _handler.Verify(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()), Times.Once);
        VerifyNotDeadLetteredAckedOrCheckpointed();
    }

    [Fact]
    public async Task StartAsync_When_StreamSetupFailsTransiently_Then_RetriesAndStartsConsuming()
    {
        // Arrange - the offset read is the reader's first database call, and at start-up the
        // database may still be coming up.
        _offsetStore.SetupSequence(s => s.GetAsync(StreamName, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TestDbException("the database system is starting up", isTransient: true))
            .ReturnsAsync((long?)null);
        var streamConsumer = CreateStreamConsumer();

        // Act - the retry waits 1 s, so the first check runs while it waits.
        await streamConsumer.StartAsync(CancellationToken.None);
        var whileRetrying = await CheckAsync(streamConsumer);
        await streamConsumer.StartupTask.WaitAsync(TimeSpan.FromSeconds(10));

        // Assert - before this change the reader gave up after logging once, and the read-model froze
        // while the service reported Healthy.
        _offsetStore.Verify(s => s.GetAsync(StreamName, It.IsAny<CancellationToken>()), Times.Exactly(2));
        _channel.Verify(c => c.BasicConsumeAsync(StreamName, false, It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<bool>(),
            It.IsAny<IDictionary<string, object?>?>(), It.IsAny<IAsyncBasicConsumer>(), It.IsAny<CancellationToken>()), Times.Once);
        whileRetrying.Status.ShouldBe(HealthStatus.Degraded);
        (await CheckAsync(streamConsumer)).Status.ShouldBe(HealthStatus.Healthy);
    }

    [Fact]
    public async Task StartAsync_When_StreamSetupFailsForAReasonThatIsNotTransient_Then_ReportsUnhealthyWithoutRetrying()
    {
        // Arrange - e.g. the offsets table was never migrated: retrying would not help.
        var failure = new TestDbException("relation \"cdc_stream_offsets\" does not exist", isTransient: false);
        _offsetStore.Setup(s => s.GetAsync(StreamName, It.IsAny<CancellationToken>())).ThrowsAsync(failure);
        var streamConsumer = CreateStreamConsumer();

        // Act
        await streamConsumer.StartAsync(CancellationToken.None);
        await streamConsumer.StartupTask.WaitAsync(TimeSpan.FromSeconds(10));
        var result = await CheckAsync(streamConsumer);

        // Assert
        result.Status.ShouldBe(HealthStatus.Unhealthy);
        result.Exception.ShouldBeSameAs(failure);
        _offsetStore.Verify(s => s.GetAsync(StreamName, It.IsAny<CancellationToken>()), Times.Once);
        _consumer.Task.IsCompleted.ShouldBeFalse(); // never consumed
    }

    [Fact]
    public async Task StartAsync_When_TheStreamDoesNotExistYet_Then_RetriesAndConsumes()
    {
        // Arrange - on a cold start the service can reach basic.consume before the cdc-topology
        // container has imported the definitions that declare the stream.
        _consumeFailures.Enqueue(new OperationInterruptedException(
            new ShutdownEventArgs(ShutdownInitiator.Peer, 404, $"NOT_FOUND - no queue '{StreamName}' in vhost '/'")));
        var streamConsumer = CreateStreamConsumer();

        // Act - the retry waits 1 s, so the first check runs while it waits.
        await streamConsumer.StartAsync(CancellationToken.None);
        var whileMissing = await CheckAsync(streamConsumer);
        await streamConsumer.StartupTask.WaitAsync(TimeSpan.FromSeconds(10));

        // Assert - before this change a missing stream was a configuration error: Failed for good.
        _channel.Verify(c => c.BasicConsumeAsync(StreamName, false, It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<bool>(),
            It.IsAny<IDictionary<string, object?>?>(), It.IsAny<IAsyncBasicConsumer>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        whileMissing.Status.ShouldBe(HealthStatus.Degraded);
        (await CheckAsync(streamConsumer)).Status.ShouldBe(HealthStatus.Healthy);
        _logger.Entries.ShouldContain(e => e.Level == LogLevel.Warning && e.Text.Contains(StreamName));
        _logger.Entries.ShouldNotContain(e => e.Level == LogLevel.Error);
    }

    [Fact]
    public async Task ProcessDelivery_When_HandlerRetryCountIsZero_Then_DeadLettersAfterOneAttempt()
    {
        // Arrange - 0 passes validation, but Polly refuses a retry strategy with no retries, so the
        // reader could not even be created.
        _handler.Setup(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TaskCanceledException("HTTP timeout"));
        var streamConsumer = CreateStreamConsumer(handlerRetryCount: 0);
        var consumer = await StartAsync(streamConsumer);

        // Act
        await DeliverAsync(consumer, offset: 5);

        // Assert
        _handler.Verify(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()), Times.Once);
        _channel.Verify(c => c.BasicPublishAsync("mango.dlx", nameof(StreamTestEvent), false,
            It.IsAny<BasicProperties>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()), Times.Once);
        _channel.Verify(c => c.BasicAckAsync(1, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CheckHealthAsync_When_TheServiceReadsNoStream_Then_ReportsHealthy()
    {
        // Arrange - every service registers the check; most read no stream and start nothing.
        var streamConsumer = CreateStreamConsumer(subscribed: false);
        await streamConsumer.StartAsync(CancellationToken.None);

        // Act
        var result = await CheckAsync(streamConsumer);

        // Assert
        result.Status.ShouldBe(HealthStatus.Healthy);
    }

    [Fact]
    public void AddRabbitMQEventBus_When_Registered_Then_AddsTheStreamConsumerCheckToHealthButNotToAlive()
    {
        // Arrange
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration["ConnectionStrings:eventbus"] = "amqp://guest:guest@localhost:5672";

        // Act
        builder.AddRabbitMQEventBus("eventbus");
        using var provider = builder.Services.BuildServiceProvider();

        // Assert - like rabbitmq-consumer: a reader that could not start fails readiness, not liveness.
        var registration = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations
            .Where(r => r.Name == RabbitMqStreamConsumerHealthCheck.Name)
            .ShouldHaveSingleItem();
        registration.Tags.ShouldNotContain("live");
        registration.FailureStatus.ShouldBe(HealthStatus.Unhealthy);
    }

    private static Task<HealthCheckResult> CheckAsync(RabbitMqStreamConsumer streamConsumer)
    {
        var check = new RabbitMqStreamConsumerHealthCheck(streamConsumer);
        var context = new HealthCheckContext
        {
            Registration = new HealthCheckRegistration(RabbitMqStreamConsumerHealthCheck.Name, check, failureStatus: null, tags: null)
        };
        return check.CheckHealthAsync(context);
    }

    private void VerifyNotDeadLetteredAckedOrCheckpointed()
    {
        _channel.Verify(c => c.BasicPublishAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(),
            It.IsAny<BasicProperties>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()), Times.Never);
        _channel.Verify(c => c.BasicAckAsync(It.IsAny<ulong>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        _offsetStore.Verify(s => s.SaveAsync(It.IsAny<string>(), It.IsAny<long>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private RabbitMqStreamConsumer CreateStreamConsumer(int handlerRetryCount = 5, bool subscribed = true)
    {
        var subscriptions = new StreamSubscriptionInfo();
        if (subscribed)
        {
            subscriptions.EventTypes.Add((StreamName, typeof(StreamTestEvent)));
        }

        _streamConsumer = new RabbitMqStreamConsumer(
            _logger,
            _provider,
            Options.Create(new EventBusOptions { SubscriptionClientName = "stream-tests", DomainName = "mango" }),
            Options.Create(new StreamConsumerOptions { CheckpointEveryMessages = 1, HandlerRetryCount = handlerRetryCount }),
            Options.Create(subscriptions),
            Options.Create(new EventBusSubscriptionInfo()),
            new RabbitMQTelemetry());
        return _streamConsumer;
    }

    private async Task<IAsyncBasicConsumer> StartAsync(RabbitMqStreamConsumer streamConsumer)
    {
        await streamConsumer.StartAsync(CancellationToken.None);
        return await _consumer.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    private static Task DeliverAsync(IAsyncBasicConsumer consumer, long offset)
        => consumer.HandleBasicDeliverAsync(
            consumerTag: "consumer-tag",
            deliveryTag: 1,
            redelivered: false,
            exchange: string.Empty,
            routingKey: nameof(StreamTestEvent),
            properties: new BasicProperties { Headers = new Dictionary<string, object?> { ["x-stream-offset"] = offset } },
            body: Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new StreamTestEvent { Name = "Pho" })));
}

public sealed record StreamTestEvent : IntegrationEvent
{
    public required string Name { get; init; }
}
