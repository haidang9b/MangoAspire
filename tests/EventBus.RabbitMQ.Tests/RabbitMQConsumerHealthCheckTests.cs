using Microsoft.Extensions.Diagnostics.HealthChecks;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;

namespace EventBus.RabbitMQ.Tests;

/// <summary>
/// REL-SAGA-002: the consumer's start-up is observed, not fire-and-forget, and the
/// <c>rabbitmq-consumer</c> health check reports it.
/// </summary>
public sealed class RabbitMQConsumerHealthCheckTests : IDisposable
{
    private readonly RecordingLogger<RabbitMQEventBus> _logger = new();
    private readonly Mock<IConnection> _connection = new();
    private readonly Mock<IChannel> _channel = new();
    private readonly ManualTimeProvider _clock = new(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
    private readonly ServiceProvider _provider;

    /// <summary>The consumer the bus registered, once <c>basic.consume</c> was called.</summary>
    private IAsyncBasicConsumer? _consumer;

    public RabbitMQConsumerHealthCheckTests()
    {
        _connection.SetupGet(c => c.IsOpen).Returns(true);
        _channel.SetupGet(c => c.IsOpen).Returns(true);
        _connection
            .Setup(c => c.CreateChannelAsync(It.IsAny<CreateChannelOptions?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(_channel.Object);

        // The broker answers basic.consume with consume-ok, which marks the consumer as running.
        _channel
            .Setup(c => c.BasicConsumeAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<string>(), It.IsAny<bool>(),
                It.IsAny<bool>(), It.IsAny<IDictionary<string, object?>?>(), It.IsAny<IAsyncBasicConsumer>(), It.IsAny<CancellationToken>()))
            .Returns(async (string _, bool _, string _, bool _, bool _, IDictionary<string, object?>? _, IAsyncBasicConsumer consumer, CancellationToken _) =>
            {
                _consumer = consumer;
                await consumer.HandleBasicConsumeOkAsync(ConsumerTag);
                return ConsumerTag;
            });

        var services = new ServiceCollection();
        services.AddSingleton(_connection.Object);
        _provider = services.BuildServiceProvider();
    }

    private const string ConsumerTag = "ctag-1";

    public void Dispose() => _provider.Dispose();

    [Fact]
    public async Task StartAsync_When_ConsumerSetupThrowsAfterConnecting_Then_ReportsUnhealthyWithTheError()
    {
        // Arrange - e.g. ACCESS_REFUSED or a queue declared with other arguments: not transient.
        var failure = new InvalidOperationException("ACCESS_REFUSED - access to queue 'orders-domain.queue' refused");
        _connection
            .Setup(c => c.CreateChannelAsync(It.IsAny<CreateChannelOptions?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(failure);
        using var bus = CreateBus();

        // Act
        await bus.StartAsync(CancellationToken.None);
        await bus.ConsumerStartupTask.WaitAsync(TimeSpan.FromSeconds(10));
        var result = await CheckAsync(bus);

        // Assert: before this change the catch only logged and the service looked healthy.
        result.Status.ShouldBe(HealthStatus.Unhealthy);
        result.Exception.ShouldBeSameAs(failure);
        result.Description.ShouldNotBeNull().ShouldContain("orders-domain.queue");
        _logger.Entries.ShouldContain(e => e.Level == LogLevel.Error);
    }

    [Fact]
    public async Task StartAsync_When_BrokerNotReachableYet_Then_ReturnsAtOnceAndReportsDegradedUntilStopped()
    {
        // Arrange - the connection wait retries for ever, so start-up must not wait for it.
        _connection.SetupGet(c => c.IsOpen).Returns(false);
        using var bus = CreateBus();

        // Act
        var start = bus.StartAsync(CancellationToken.None);
        var whileStarting = await CheckAsync(bus);
        await bus.StopAsync(CancellationToken.None);

        // Assert
        start.IsCompletedSuccessfully.ShouldBeTrue();
        whileStarting.Status.ShouldBe(HealthStatus.Degraded);
        bus.ConsumerStartupTask.IsCompleted.ShouldBeTrue(); // the stop ended the wait
        _connection.Verify(c => c.CreateChannelAsync(It.IsAny<CreateChannelOptions?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CheckHealthAsync_When_ConsumerStarted_Then_ReportsHealthyUntilTheChannelCloses()
    {
        // Arrange
        using var bus = CreateBus();
        await bus.StartAsync(CancellationToken.None);
        await bus.ConsumerStartupTask.WaitAsync(TimeSpan.FromSeconds(10));

        // Act
        var consuming = await CheckAsync(bus);
        _channel.SetupGet(c => c.IsOpen).Returns(false); // e.g. the broker restarted
        var channelClosed = await CheckAsync(bus);

        // Assert
        consuming.Status.ShouldBe(HealthStatus.Healthy);
        channelClosed.Status.ShouldBe(HealthStatus.Unhealthy);
    }

    [Fact]
    public async Task StartAsync_When_ConnectionDropsDuringSetup_Then_WaitsForItAgainAndConsumes()
    {
        // Arrange - the connection closes between the IsOpen check and the declares: not a
        // configuration error, so it must not leave the consumer Failed for good.
        _connection.SetupSequence(c => c.CreateChannelAsync(It.IsAny<CreateChannelOptions?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AlreadyClosedException(new ShutdownEventArgs(ShutdownInitiator.Peer, 320, "CONNECTION_FORCED")))
            .ReturnsAsync(_channel.Object);
        using var bus = CreateBus();

        // Act
        await bus.StartAsync(CancellationToken.None);
        await bus.ConsumerStartupTask.WaitAsync(TimeSpan.FromSeconds(10));

        // Assert
        (await CheckAsync(bus)).Status.ShouldBe(HealthStatus.Healthy);
        bus.ConsumingSince.ShouldNotBeNull();
        _connection.Verify(c => c.CreateChannelAsync(It.IsAny<CreateChannelOptions?>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task StartAsync_When_BrokerUnreachableWhenTheConnectionIsFirstCreated_Then_RetriesAndConsumes()
    {
        // Arrange - Aspire creates the connection lazily, in the IConnection singleton's factory, which
        // throws BrokerUnreachableException once its own connect retries are spent. The container does
        // not cache a factory's exception, so resolving the connection again connects again.
        var resolves = 0;
        var services = new ServiceCollection();
        services.AddSingleton<IConnection>(_ => ++resolves == 1
            ? throw new BrokerUnreachableException(new IOException("Connection refused"))
            : _connection.Object);
        using var provider = services.BuildServiceProvider();
        using var bus = CreateBus(provider: provider);

        // Act
        await bus.StartAsync(CancellationToken.None);
        await bus.ConsumerStartupTask.WaitAsync(TimeSpan.FromSeconds(10));

        // Assert - before this change the consumer was Failed for good, so ConsumingSince stayed null
        // and the saga timeout sweeper stayed paused until someone restarted the service.
        (await CheckAsync(bus)).Status.ShouldBe(HealthStatus.Healthy);
        bus.ConsumingSince.ShouldBe(_clock.Start);
        resolves.ShouldBe(2);
    }

    [Theory]
    [InlineData(403, "ACCESS_REFUSED")]
    [InlineData(406, "PRECONDITION_FAILED")]
    [InlineData(530, "NOT_ALLOWED")]
    public async Task StartAsync_When_ChannelRefusesTheSetup_Then_ReportsUnhealthyWithoutRetrying(int replyCode, string replyText)
    {
        // Arrange - a channel-level refusal is a configuration error; retrying would not help.
        _connection
            .Setup(c => c.CreateChannelAsync(It.IsAny<CreateChannelOptions?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationInterruptedException(new ShutdownEventArgs(ShutdownInitiator.Peer, (ushort)replyCode, replyText)));
        using var bus = CreateBus();

        // Act
        await bus.StartAsync(CancellationToken.None);
        await bus.ConsumerStartupTask.WaitAsync(TimeSpan.FromSeconds(10));

        // Assert
        (await CheckAsync(bus)).Status.ShouldBe(HealthStatus.Unhealthy);
        _connection.Verify(c => c.CreateChannelAsync(It.IsAny<CreateChannelOptions?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ConsumingSince_When_ConsumerStartsThenItsChannelCloses_Then_IsSetResetAndRestarted()
    {
        // Arrange - the saga sweeper waits for an unbroken consuming period (REL-SAGA-002, OQ-8).
        using var bus = CreateBus();
        var beforeStart = bus.ConsumingSince;
        await bus.StartAsync(CancellationToken.None);
        await bus.ConsumerStartupTask.WaitAsync(TimeSpan.FromSeconds(10));

        // Act
        var consuming = bus.ConsumingSince;
        _clock.Advance(TimeSpan.FromMinutes(5));
        _channel.SetupGet(c => c.IsOpen).Returns(false);
        var channelClosed = bus.ConsumingSince;
        _clock.Advance(TimeSpan.FromMinutes(1));
        _channel.SetupGet(c => c.IsOpen).Returns(true);
        var reopened = bus.ConsumingSince;

        // Assert - the period restarts when the channel is back, it does not carry on.
        beforeStart.ShouldBeNull();
        consuming.ShouldBe(_clock.Start);
        channelClosed.ShouldBeNull();
        reopened.ShouldBe(_clock.Start + TimeSpan.FromMinutes(6));
    }

    [Fact]
    public async Task ConsumingSince_When_ChannelShutsDownAndRecoversBetweenTwoReads_Then_StartsALaterPeriod()
    {
        // Arrange - the client recovers the channel before anyone reads IsOpen; only the shutdown
        // event shows there was a break.
        using var bus = CreateBus();
        await bus.StartAsync(CancellationToken.None);
        await bus.ConsumerStartupTask.WaitAsync(TimeSpan.FromSeconds(10));
        var consuming = bus.ConsumingSince;
        _clock.Advance(TimeSpan.FromMinutes(5));

        // Act
        _channel.Raise(c => c.ChannelShutdownAsync += null, _channel.Object,
            new ShutdownEventArgs(ShutdownInitiator.Peer, 320, "CONNECTION_FORCED"));
        var afterBreak = bus.ConsumingSince;

        // Assert
        consuming.ShouldBe(_clock.Start);
        afterBreak.ShouldBe(_clock.Start + TimeSpan.FromMinutes(5));
    }

    [Fact]
    public async Task ConsumingSince_When_BrokerCancelsTheConsumer_Then_IsNullAndHealthIsUnhealthy()
    {
        // Arrange (review M-a): an open channel is not enough; e.g. the queue was deleted.
        using var bus = CreateBus();
        await bus.StartAsync(CancellationToken.None);
        await bus.ConsumerStartupTask.WaitAsync(TimeSpan.FromSeconds(10));

        // Act
        await _consumer.ShouldNotBeNull().HandleBasicCancelAsync(ConsumerTag);

        // Assert
        bus.ConsumingSince.ShouldBeNull();
        (await CheckAsync(bus)).Status.ShouldBe(HealthStatus.Unhealthy);
    }

    [Fact]
    public async Task ConsumingSince_When_ConsumerIsCancelledAndRegisteredAgainBetweenTwoReads_Then_StartsALaterPeriod()
    {
        // Arrange - only the consumer's unregistration shows there was a break.
        using var bus = CreateBus();
        await bus.StartAsync(CancellationToken.None);
        await bus.ConsumerStartupTask.WaitAsync(TimeSpan.FromSeconds(10));
        var consuming = bus.ConsumingSince;
        _clock.Advance(TimeSpan.FromMinutes(5));
        var consumer = _consumer.ShouldNotBeNull();

        // Act
        await consumer.HandleBasicCancelAsync(ConsumerTag);
        await consumer.HandleBasicConsumeOkAsync(ConsumerTag);
        var afterBreak = bus.ConsumingSince;

        // Assert
        consuming.ShouldBe(_clock.Start);
        afterBreak.ShouldBe(_clock.Start + TimeSpan.FromMinutes(5));
    }

    [Fact]
    public async Task StartAsync_When_ABindingFailsBecauseTheConnectionClosed_Then_DropsThatChannelAndSetsUpAgain()
    {
        // Arrange (review M-d, N-f): the client library closes the connection mid set-up.
        var binds = 0;
        _channel
            .Setup(c => c.QueueBindAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<IDictionary<string, object?>?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Returns(() => ++binds == 2
                ? Task.FromException(new AlreadyClosedException(new ShutdownEventArgs(ShutdownInitiator.Library, 0, "End of stream")))
                : Task.CompletedTask);
        var rabbitMQInfo = new RabbitMQInfo();
        rabbitMQInfo.EventTypes.Add(("orders.events", typeof(StockReservedTestEvent)));
        using var bus = CreateBus(rabbitMQInfo);

        // Act
        await bus.StartAsync(CancellationToken.None);
        await bus.ConsumerStartupTask.WaitAsync(TimeSpan.FromSeconds(10));

        // Assert - the half set-up channel was disposed, a new one consumed only after binding.
        (await CheckAsync(bus)).Status.ShouldBe(HealthStatus.Healthy);
        _channel.Verify(c => c.DisposeAsync(), Times.Once);
        _connection.Verify(c => c.CreateChannelAsync(It.IsAny<CreateChannelOptions?>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        _channel.Verify(c => c.BasicConsumeAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<string>(), It.IsAny<bool>(),
            It.IsAny<bool>(), It.IsAny<IDictionary<string, object?>?>(), It.IsAny<IAsyncBasicConsumer>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ConsumingSince_When_SetupFails_Then_StaysNull()
    {
        // Arrange
        _connection
            .Setup(c => c.CreateChannelAsync(It.IsAny<CreateChannelOptions?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("boom"));
        using var bus = CreateBus();

        // Act
        await bus.StartAsync(CancellationToken.None);
        await bus.ConsumerStartupTask.WaitAsync(TimeSpan.FromSeconds(10));

        // Assert
        bus.ConsumingSince.ShouldBeNull();
    }

    private static Task<HealthCheckResult> CheckAsync(RabbitMQEventBus bus)
    {
        var check = new RabbitMQConsumerHealthCheck(bus);
        var context = new HealthCheckContext
        {
            Registration = new HealthCheckRegistration(RabbitMQConsumerHealthCheck.Name, check, failureStatus: null, tags: null)
        };
        return check.CheckHealthAsync(context);
    }

    private RabbitMQEventBus CreateBus(RabbitMQInfo? rabbitMQInfo = null, IServiceProvider? provider = null) => new(
        _logger,
        provider ?? _provider,
        Options.Create(new EventBusOptions { SubscriptionClientName = "orders-domain.queue", DomainName = "orders-domain.events" }),
        Options.Create(new EventBusSubscriptionInfo()),
        Options.Create(rabbitMQInfo ?? new RabbitMQInfo()),
        new RabbitMQTelemetry(),
        _clock);

    /// <summary>A clock the test moves by hand; timers (the set-up retry delay) still run in real time.</summary>
    private sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public DateTimeOffset Start { get; } = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
