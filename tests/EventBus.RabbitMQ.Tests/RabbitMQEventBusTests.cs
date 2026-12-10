using OpenTelemetry;
using OpenTelemetry.Context.Propagation;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace EventBus.RabbitMQ.Tests;

public sealed class RabbitMQEventBusTests : IDisposable
{
    private const string CardNumber = "4111111111111111";

    // The receive span of this file's own test event. The listener sees every span of the
    // EventBusRabbitMQ source in the process, including the "{routingKey} publish" spans of
    // RabbitMQEventBusPublishTests, which xUnit runs in parallel with this class.
    private const string ReceiveSpanName = nameof(CardPaymentRequestedTestEvent) + " receive";

    private readonly RecordingLogger<RabbitMQEventBus> _logger = new();
    private readonly Mock<IIntegrationEventHandler> _handler = new();
    private readonly List<Activity> _spans = [];
    private readonly ActivityListener _listener;
    private readonly ServiceProvider _provider;

    public RabbitMQEventBusTests()
    {
        var services = new ServiceCollection();
        services.AddKeyedTransient<IIntegrationEventHandler>(typeof(CardPaymentRequestedTestEvent), (_, _) => _handler.Object);
        _provider = services.BuildServiceProvider();

        _listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == RabbitMQTelemetry.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                if (activity.OperationName == ReceiveSpanName)
                {
                    lock (_spans)
                    {
                        _spans.Add(activity);
                    }
                }
            }
        };
        ActivitySource.AddActivityListener(_listener);
    }

    public void Dispose()
    {
        _listener.Dispose();
        _provider.Dispose();
    }

    [Fact]
    public async Task OnMessageReceived_When_MessageHandled_Then_ReceiveSpanOmitsCardData()
    {
        // Arrange
        _handler.Setup(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        using var bus = CreateBus();

        // Act
        await bus.OnMessageReceived(this, Deliver(PaymentRequested(firstName: "Ada")));

        // Assert
        Activity span;
        lock (_spans)
        {
            span = _spans.ShouldHaveSingleItem();
        }
        string.Join(" | ", span.TagObjects.Select(t => $"{t.Key}={t.Value}")).ShouldNotContain(CardNumber);
    }

    [Fact]
    public async Task OnMessageReceived_When_HandlerThrows_Then_LogsOmitCardData()
    {
        // Arrange
        _handler.Setup(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Payment gateway unavailable"));
        using var bus = CreateBus();

        // Act
        await bus.OnMessageReceived(this, Deliver(PaymentRequested(firstName: "Ada")));

        // Assert
        var warning = _logger.Entries.Where(e => e.Level == LogLevel.Warning).ShouldHaveSingleItem();
        warning.Text.ShouldContain("CardPaymentRequestedTestEvent");
        warning.Text.ShouldContain("Payment gateway unavailable");
        _logger.Entries.ShouldAllBe(e => !e.Text.Contains(CardNumber));
    }

    [Fact]
    public async Task OnMessageReceived_When_BodyContainsFormerFaultHookText_Then_HandlesMessageNormally()
    {
        // Arrange: the removed test hook dead-lettered any message containing this user-typeable text.
        _handler.Setup(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        using var bus = CreateBus();

        // Act
        await bus.OnMessageReceived(this, Deliver(PaymentRequested(firstName: "throw-fake-exception")));

        // Assert
        _handler.Verify(h => h.HandleAsync(It.Is<IntegrationEvent>(e =>
            ((CardPaymentRequestedTestEvent)e).FirstName == "throw-fake-exception"), It.IsAny<CancellationToken>()), Times.Once);
        _logger.Entries.ShouldNotContain(e => e.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task OnMessageReceived_When_Handled_Then_AcksOnTheChannelThatDeliveredIt()
    {
        // Arrange (REL-SAGA-002 review M-c): a delivery tag only means something on its own channel,
        // so a set-up retry that replaced the bus's consumer channel must not receive the ack.
        _handler.Setup(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var deliveringChannel = new Mock<IChannel>();
        var consumer = new AsyncEventingBasicConsumer(deliveringChannel.Object);
        using var bus = CreateBus();

        // Act
        await bus.OnMessageReceived(consumer, Deliver(PaymentRequested(firstName: "Ada")));

        // Assert
        deliveringChannel.Verify(c => c.BasicAckAsync(1, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task OnMessageReceived_When_HandlerThrows_Then_DeadLettersAndAcksOnTheChannelThatDeliveredIt()
    {
        // Arrange
        _handler.Setup(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("boom"));
        var deliveringChannel = new Mock<IChannel>();
        var consumer = new AsyncEventingBasicConsumer(deliveringChannel.Object);
        using var bus = CreateBus();

        // Act
        await bus.OnMessageReceived(consumer, Deliver(PaymentRequested(firstName: "Ada")));

        // Assert
        deliveringChannel.Verify(c => c.BasicPublishAsync("mango.dlx", nameof(CardPaymentRequestedTestEvent), true,
            It.IsAny<BasicProperties>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()), Times.Once);
        deliveringChannel.Verify(c => c.BasicAckAsync(1, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task OnMessageReceived_When_Delivered_Then_TheHandlerGetsTheStoppingToken()
    {
        // Arrange - REFACTOR-CONFIG-001: not CancellationToken.None, so a shutdown can stop it.
        CancellationToken received = default;
        _handler.Setup(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()))
            .Callback<IntegrationEvent, CancellationToken>((_, token) => received = token)
            .Returns(Task.CompletedTask);
        using var bus = CreateBus();

        // Act
        await bus.OnMessageReceived(this, Deliver(PaymentRequested(firstName: "Ada")));
        await bus.StopAsync(CancellationToken.None);

        // Assert
        received.CanBeCanceled.ShouldBeTrue();
        received.IsCancellationRequested.ShouldBeTrue();
    }

    [Fact]
    public async Task OnMessageReceived_When_StoppedWhileHandling_Then_NeitherAcksNorDeadLetters()
    {
        // Arrange - the unacked message is redelivered when the channel closes; dead-lettering it
        // would lose it to a restart.
        var deliveringChannel = new Mock<IChannel>();
        var consumer = new AsyncEventingBasicConsumer(deliveringChannel.Object);
        using var bus = CreateBus();
        _handler.Setup(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()))
            .Returns(async (IntegrationEvent _, CancellationToken token) =>
            {
                await bus.StopAsync(CancellationToken.None);
                token.ThrowIfCancellationRequested();
            });

        // Act
        await bus.OnMessageReceived(consumer, Deliver(PaymentRequested(firstName: "Ada")));

        // Assert
        deliveringChannel.Verify(c => c.BasicAckAsync(It.IsAny<ulong>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        deliveringChannel.Verify(c => c.BasicPublishAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(),
            It.IsAny<BasicProperties>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task OnMessageReceived_When_TheHandlerTimesOutOnItsOwn_Then_DeadLettersAsBefore()
    {
        // Arrange - a cancellation that is not the shutdown is an ordinary failure.
        _handler.Setup(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TaskCanceledException("HTTP timeout"));
        var deliveringChannel = new Mock<IChannel>();
        var consumer = new AsyncEventingBasicConsumer(deliveringChannel.Object);
        using var bus = CreateBus();

        // Act
        await bus.OnMessageReceived(consumer, Deliver(PaymentRequested(firstName: "Ada")));

        // Assert
        deliveringChannel.Verify(c => c.BasicPublishAsync("mango.dlx", nameof(CardPaymentRequestedTestEvent), true,
            It.IsAny<BasicProperties>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()), Times.Once);
        deliveringChannel.Verify(c => c.BasicAckAsync(1, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task OnMessageReceived_When_TraceparentHeaderPresent_Then_ReceiveSpanIsAConsumerInThatTrace()
    {
        // Arrange - BUG-TRACE-001: the header as the publisher injects it on .NET 11 (flags 03: sampled
        // plus W3C level 2's random trace id), in bytes, the way RabbitMQ delivers it. Unit tests build
        // no OpenTelemetry SDK, so install the propagator its static constructor sets in every service
        // before the bus reads it.
        Sdk.SetDefaultTextMapPropagator(new CompositeTextMapPropagator([new TraceContextPropagator(), new BaggagePropagator()]));
        _handler.Setup(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var traceId = ActivityTraceId.CreateRandom();
        var publishSpanId = ActivitySpanId.CreateRandom();
        var properties = new BasicProperties
        {
            Headers = new Dictionary<string, object?> { ["traceparent"] = Encoding.UTF8.GetBytes($"00-{traceId}-{publishSpanId}-03") }
        };
        using var bus = CreateBus();

        // Act
        await bus.OnMessageReceived(this, Deliver(PaymentRequested(firstName: "Ada"), properties));

        // Assert
        Activity span;
        lock (_spans)
        {
            span = _spans.ShouldHaveSingleItem();
        }

        span.Kind.ShouldBe(ActivityKind.Consumer);
        span.TraceId.ShouldBe(traceId);
        span.ParentSpanId.ShouldBe(publishSpanId);
    }

    [Fact]
    public async Task OnMessageReceived_When_NoSubscriptionHasTheRoutingKey_Then_AcksWithoutCallingAHandler()
    {
        // Arrange (PERF-API-001: routing keys are now looked up in a map built once)
        var deliveringChannel = new Mock<IChannel>();
        var consumer = new AsyncEventingBasicConsumer(deliveringChannel.Object);
        using var bus = CreateBus();
        var delivery = new BasicDeliverEventArgs(
            consumerTag: "payments-tests",
            deliveryTag: 1,
            redelivered: false,
            exchange: "mango",
            routingKey: "SomeUnsubscribedEvent",
            properties: new BasicProperties(),
            body: Encoding.UTF8.GetBytes("{}"));

        // Act
        await bus.OnMessageReceived(consumer, delivery);

        // Assert
        _handler.Verify(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()), Times.Never);
        _logger.Entries.ShouldContain(e => e.Level == LogLevel.Warning && e.Text.Contains("SomeUnsubscribedEvent"));
        deliveringChannel.Verify(c => c.BasicAckAsync(1, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task OnMessageReceived_When_TheEventTypeHasAnEventName_Then_ResolvesItByThatRoutingKey()
    {
        // Arrange - the map is keyed like the bindings: the EventName attribute, not the type name.
        var namedHandler = new Mock<IIntegrationEventHandler>();
        var services = new ServiceCollection();
        services.AddKeyedTransient<IIntegrationEventHandler>(typeof(NamedTestEvent), (_, _) => namedHandler.Object);
        using var provider = services.BuildServiceProvider();
        var rabbitMQInfo = new RabbitMQInfo();
        rabbitMQInfo.EventTypes.Add(("payments", typeof(CardPaymentRequestedTestEvent)));
        rabbitMQInfo.EventTypes.Add(("cdc", typeof(NamedTestEvent)));
        using var bus = new RabbitMQEventBus(
            _logger,
            provider,
            Options.Create(new EventBusOptions { SubscriptionClientName = "payments-tests", DomainName = "mango" }),
            Options.Create(new EventBusSubscriptionInfo()),
            Options.Create(rabbitMQInfo),
            new RabbitMQTelemetry());
        var delivery = new BasicDeliverEventArgs(
            consumerTag: "payments-tests",
            deliveryTag: 1,
            redelivered: false,
            exchange: "cdc",
            routingKey: NamedTestEvent.RoutingKey,
            properties: new BasicProperties(),
            body: Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new NamedTestEvent { Name = "Ada" })));

        // Act
        await bus.OnMessageReceived(this, delivery);

        // Assert
        namedHandler.Verify(h => h.HandleAsync(It.Is<IntegrationEvent>(e => ((NamedTestEvent)e).Name == "Ada"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ProcessEvent_When_SameHandlerSubscribedFromTwoExchanges_Then_HandlerRunsOnce()
    {
        // Arrange - AC-13: one handler subscribed from two exchanges is one keyed registration
        var services = new ServiceCollection();
        var calls = new HandlerCalls();
        services.AddSingleton(calls);
        var builder = new TestEventBusBuilder(services);
        builder.AddSubscription<CardPaymentRequestedTestEvent, CountingPaymentHandler>("catalog");
        builder.AddSubscription<CardPaymentRequestedTestEvent, CountingPaymentHandler>("orders");
        await using var provider = services.BuildServiceProvider();
        var rabbitMQInfo = provider.GetRequiredService<IOptions<RabbitMQInfo>>();
        using var bus = new RabbitMQEventBus(
            _logger,
            provider,
            Options.Create(new EventBusOptions { SubscriptionClientName = "payments-tests", DomainName = "mango" }),
            Options.Create(new EventBusSubscriptionInfo()),
            rabbitMQInfo,
            new RabbitMQTelemetry());

        // Act
        await bus.OnMessageReceived(this, Deliver(PaymentRequested(firstName: "Ada")));

        // Assert
        calls.Count.ShouldBe(1);
    }

    private RabbitMQEventBus CreateBus()
    {
        var rabbitMQInfo = new RabbitMQInfo();
        rabbitMQInfo.EventTypes.Add(("payments", typeof(CardPaymentRequestedTestEvent)));

        return new RabbitMQEventBus(
            _logger,
            _provider,
            Options.Create(new EventBusOptions { SubscriptionClientName = "payments-tests", DomainName = "mango" }),
            Options.Create(new EventBusSubscriptionInfo()),
            Options.Create(rabbitMQInfo),
            new RabbitMQTelemetry());
    }

    private static CardPaymentRequestedTestEvent PaymentRequested(string firstName) => new()
    {
        CardNumber = CardNumber,
        Cvv = "737",
        ExpiryMonthYear = "1230",
        FirstName = firstName
    };

    private static BasicDeliverEventArgs Deliver(CardPaymentRequestedTestEvent @event, BasicProperties? properties = null) => new(
        consumerTag: "payments-tests",
        deliveryTag: 1,
        redelivered: false,
        exchange: "mango",
        routingKey: nameof(CardPaymentRequestedTestEvent),
        properties: properties ?? new BasicProperties(),
        body: Encoding.UTF8.GetBytes(JsonSerializer.Serialize(@event)));
}

public sealed record CardPaymentRequestedTestEvent : IntegrationEvent
{
    public required string CardNumber { get; init; }

    public required string Cvv { get; init; }

    public required string ExpiryMonthYear { get; init; }

    public required string FirstName { get; init; }
}

[EventName(RoutingKey)]
public sealed record NamedTestEvent : IntegrationEvent
{
    public const string RoutingKey = "mango.public.named_test";

    public required string Name { get; init; }
}

public sealed class HandlerCalls
{
    public int Count { get; set; }
}

public sealed class CountingPaymentHandler(HandlerCalls calls) : IIntegrationEventHandler<CardPaymentRequestedTestEvent>
{
    public Task HandleAsync(CardPaymentRequestedTestEvent @event, CancellationToken cancellationToken)
    {
        calls.Count++;
        return Task.CompletedTask;
    }
}

internal sealed class TestEventBusBuilder(IServiceCollection services) : IEventBusBuilder
{
    public IServiceCollection Services => services;
}
