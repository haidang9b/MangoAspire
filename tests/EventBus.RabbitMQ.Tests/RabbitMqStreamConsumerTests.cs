using Microsoft.Extensions.Logging.Abstractions;
using RabbitMQ.Client;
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
    private readonly ServiceProvider _provider;
    private RabbitMqStreamConsumer? _streamConsumer;

    public RabbitMqStreamConsumerTests()
    {
        var connection = new Mock<IConnection>();
        connection.SetupGet(c => c.IsOpen).Returns(true);
        connection.Setup(c => c.CreateChannelAsync(It.IsAny<CreateChannelOptions?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(_channel.Object);
        _channel.Setup(c => c.BasicConsumeAsync(StreamName, false, It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<bool>(),
                It.IsAny<IDictionary<string, object?>?>(), It.IsAny<IAsyncBasicConsumer>(), It.IsAny<CancellationToken>()))
            .Callback<string, bool, string, bool, bool, IDictionary<string, object?>?, IAsyncBasicConsumer, CancellationToken>(
                (_, _, _, _, _, _, consumer, _) => _consumer.TrySetResult(consumer))
            .ReturnsAsync("consumer-tag");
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

    private void VerifyNotDeadLetteredAckedOrCheckpointed()
    {
        _channel.Verify(c => c.BasicPublishAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(),
            It.IsAny<BasicProperties>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()), Times.Never);
        _channel.Verify(c => c.BasicAckAsync(It.IsAny<ulong>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        _offsetStore.Verify(s => s.SaveAsync(It.IsAny<string>(), It.IsAny<long>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private RabbitMqStreamConsumer CreateStreamConsumer(int handlerRetryCount = 5)
    {
        var subscriptions = new StreamSubscriptionInfo();
        subscriptions.EventTypes.Add((StreamName, typeof(StreamTestEvent)));

        _streamConsumer = new RabbitMqStreamConsumer(
            NullLogger<RabbitMqStreamConsumer>.Instance,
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
