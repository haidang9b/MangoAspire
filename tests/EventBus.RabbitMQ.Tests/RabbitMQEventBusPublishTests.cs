using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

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
    public async Task PublishAsync_When_BrokerNacksEveryAttempt_Then_RetriesAndThrows()
    {
        // Arrange - the outbox treats an exception as "not delivered" and keeps the row Pending.
        SetupPublish().ThrowsAsync(new PublishException(publishSequenceNumber: 1, isReturn: false));
        using var bus = CreateBus();

        // Act & Assert
        await Should.ThrowAsync<PublishException>(() => bus.PublishAsync(new StockReservedTestEvent(Guid.NewGuid())));
        VerifyPublishAttempts(Times.Exactly(2));
        _channelOptions.Count.ShouldBe(2); // the failed channel is replaced before the retry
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
    public async Task PublishAsync_When_NoQueueBound_Then_LogsWarningWithoutThrowing()
    {
        // Arrange - a basic.return: confirmed, but routed to no queue. Retrying cannot fix that.
        SetupPublish().ThrowsAsync(new PublishException(publishSequenceNumber: 1, isReturn: true));
        using var bus = CreateBus();

        // Act
        await bus.PublishAsync(new StockReservedTestEvent(Guid.NewGuid()));

        // Assert
        var warning = _logger.Entries.Where(e => e.Level == LogLevel.Warning).ShouldHaveSingleItem();
        warning.Text.ShouldContain(nameof(StockReservedTestEvent));
        VerifyPublishAttempts(Times.Once());
    }

    private void VerifyPublishAttempts(Times times)
        => _channel.Verify(c => c.BasicPublishAsync(
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<BasicProperties>(),
            It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()), times);

    private Moq.Language.Flow.ISetup<IChannel, ValueTask> SetupPublish()
        => _channel.Setup(c => c.BasicPublishAsync(
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<BasicProperties>(),
            It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()));

    private RabbitMQEventBus CreateBus() => new(
        _logger,
        _provider,
        Options.Create(new EventBusOptions { SubscriptionClientName = "publish-tests", DomainName = "mango", RetryCount = 1 }),
        Options.Create(new EventBusSubscriptionInfo()),
        Options.Create(new RabbitMQInfo()),
        new RabbitMQTelemetry());
}

public sealed record StockReservedTestEvent(Guid CorrelationId) : IntegrationEvent;
