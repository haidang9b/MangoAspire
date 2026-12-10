using RabbitMQ.Client;

namespace EventBus.RabbitMQ.Tests;

/// <summary>
/// PERF-API-001: the queue consumer sets a prefetch window (<c>basic.qos</c>) before it consumes, so
/// the broker no longer pushes the whole backlog into the service.
/// </summary>
public sealed class RabbitMQEventBusPrefetchTests : IDisposable
{
    private readonly Mock<IConnection> _connection = new();
    private readonly Mock<IChannel> _channel = new();
    private readonly List<string> _calls = [];
    private readonly ServiceProvider _provider;

    public RabbitMQEventBusPrefetchTests()
    {
        _connection.SetupGet(c => c.IsOpen).Returns(true);
        _channel.SetupGet(c => c.IsOpen).Returns(true);
        _connection
            .Setup(c => c.CreateChannelAsync(It.IsAny<CreateChannelOptions?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(_channel.Object);
        _channel
            .Setup(c => c.BasicQosAsync(It.IsAny<uint>(), It.IsAny<ushort>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Callback(() => _calls.Add("basic.qos"))
            .Returns(Task.CompletedTask);
        _channel
            .Setup(c => c.BasicConsumeAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<string>(), It.IsAny<bool>(),
                It.IsAny<bool>(), It.IsAny<IDictionary<string, object?>?>(), It.IsAny<IAsyncBasicConsumer>(), It.IsAny<CancellationToken>()))
            .Callback(() => _calls.Add("basic.consume"))
            .ReturnsAsync("ctag-1");

        var services = new ServiceCollection();
        services.AddSingleton(_connection.Object);
        _provider = services.BuildServiceProvider();
    }

    public void Dispose() => _provider.Dispose();

    [Theory]
    [InlineData(null, 20)] // the default
    [InlineData(5, 5)]     // EventBus:PrefetchCount
    public async Task StartAsync_When_TheConsumerStarts_Then_SetsThePrefetchWindowBeforeConsuming(int? configured, int expected)
    {
        // Arrange
        var options = new EventBusOptions { SubscriptionClientName = "orders-domain.queue", DomainName = "orders-domain.events" };
        if (configured is { } prefetch)
        {
            options.PrefetchCount = (ushort)prefetch;
        }

        using var bus = new RabbitMQEventBus(
            new RecordingLogger<RabbitMQEventBus>(),
            _provider,
            Options.Create(options),
            Options.Create(new EventBusSubscriptionInfo()),
            Options.Create(new RabbitMQInfo()),
            new RabbitMQTelemetry());

        // Act
        await bus.StartAsync(CancellationToken.None);
        await bus.ConsumerStartupTask.WaitAsync(TimeSpan.FromSeconds(10));

        // Assert - per consumer (global: false), no byte limit, and set before basic.consume.
        _channel.Verify(c => c.BasicQosAsync(0, (ushort)expected, false, It.IsAny<CancellationToken>()), Times.Once);
        _calls.ShouldBe(["basic.qos", "basic.consume"]);
    }
}
