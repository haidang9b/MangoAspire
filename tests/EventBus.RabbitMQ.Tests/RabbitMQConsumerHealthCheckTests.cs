using Microsoft.Extensions.Diagnostics.HealthChecks;
using RabbitMQ.Client;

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
    private readonly ServiceProvider _provider;

    public RabbitMQConsumerHealthCheckTests()
    {
        _connection.SetupGet(c => c.IsOpen).Returns(true);
        _channel.SetupGet(c => c.IsOpen).Returns(true);
        _connection
            .Setup(c => c.CreateChannelAsync(It.IsAny<CreateChannelOptions?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(_channel.Object);

        var services = new ServiceCollection();
        services.AddSingleton(_connection.Object);
        _provider = services.BuildServiceProvider();
    }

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

    private static Task<HealthCheckResult> CheckAsync(RabbitMQEventBus bus)
    {
        var check = new RabbitMQConsumerHealthCheck(bus);
        var context = new HealthCheckContext
        {
            Registration = new HealthCheckRegistration(RabbitMQConsumerHealthCheck.Name, check, failureStatus: null, tags: null)
        };
        return check.CheckHealthAsync(context);
    }

    private RabbitMQEventBus CreateBus() => new(
        _logger,
        _provider,
        Options.Create(new EventBusOptions { SubscriptionClientName = "orders-domain.queue", DomainName = "orders-domain.events" }),
        Options.Create(new EventBusSubscriptionInfo()),
        Options.Create(new RabbitMQInfo()),
        new RabbitMQTelemetry());
}
