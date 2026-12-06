using OpenTelemetry;
using OpenTelemetry.Context.Propagation;
using OpenTelemetry.Trace;
using RabbitMQ.Client;
using System.Diagnostics;

namespace EventBus.RabbitMQ.Tests;

/// <summary>
/// The publish under the OpenTelemetry SDK the services run, with its default parent-based sampler
/// (BUG-TRACE-001, AC-13). Runs on its own: an <see cref="ActivitySource"/> takes the highest sampling
/// result of all listeners, so another test's sample-everything listener would hide what the SDK
/// decides.
/// </summary>
[Collection(OpenTelemetrySdkCollection.Name)]
public sealed class RabbitMQEventBusTracingTests : IDisposable
{
    private readonly Mock<IConnection> _connection = new();
    private readonly Mock<IChannel> _channel = new();
    private readonly ServiceProvider _provider;

    public RabbitMQEventBusTracingTests()
    {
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
    public async Task PublishAsync_When_TheCurrentSpanIsNotSampled_Then_InjectsItsContextUnrecorded()
    {
        // Arrange - the outbox relay's span for an unsampled checkout: created, not recorded. The SDK
        // samples the bus's publish span out (local unsampled parent), so the bus falls back to the
        // current span's context; without that the consumer would start a new trace.
        Sdk.SetDefaultTextMapPropagator(new CompositeTextMapPropagator([new TraceContextPropagator(), new BaggagePropagator()]));
        using var tracerProvider = Sdk.CreateTracerProviderBuilder()
            .AddSource(RabbitMQTelemetry.ActivitySourceName)
            .Build();
        BasicProperties? sent = null;
        _channel.Setup(c => c.BasicPublishAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<BasicProperties>(),
                It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, bool, BasicProperties, ReadOnlyMemory<byte>, CancellationToken>(
                (_, _, _, properties, _, _) => sent = properties)
            .Returns(ValueTask.CompletedTask);
        using var bus = CreateBus();
        using var relay = new Activity(nameof(StockReservedTestEvent) + " outbox relay").SetIdFormat(ActivityIdFormat.W3C);
        relay.ActivityTraceFlags = ActivityTraceFlags.None;
        relay.Start();

        // Act
        await bus.PublishAsync(new StockReservedTestEvent(Guid.NewGuid()));

        // Assert
        sent.ShouldNotBeNull();
        sent.Headers.ShouldNotBeNull();
        var injected = ActivityContext.Parse(sent.Headers["traceparent"].ShouldBeOfType<string>(), null);
        injected.TraceId.ShouldBe(relay.TraceId);
        injected.SpanId.ShouldBe(relay.SpanId);
        injected.TraceFlags.HasFlag(ActivityTraceFlags.Recorded).ShouldBeFalse();
    }

    private RabbitMQEventBus CreateBus() => new(
        new RecordingLogger<RabbitMQEventBus>(),
        _provider,
        Options.Create(new EventBusOptions { SubscriptionClientName = "tracing-tests", DomainName = "mango", RetryCount = 1 }),
        Options.Create(new EventBusSubscriptionInfo()),
        Options.Create(new RabbitMQInfo()),
        new RabbitMQTelemetry());
}

/// <summary>Runs after the parallel tests, on its own, so no other listener samples the event bus's source meanwhile.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class OpenTelemetrySdkCollection
{
    public const string Name = "OpenTelemetry SDK";
}
