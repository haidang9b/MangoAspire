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
    private readonly List<IServiceProvider> _handlerScopes = [];
    private readonly List<Activity> _spans = [];
    private readonly ActivityListener _listener;
    private readonly ServiceProvider _provider;

    public RabbitMQEventBusTests()
    {
        var services = new ServiceCollection();
        services.AddKeyedTransient<IIntegrationEventHandler>(typeof(CardPaymentRequestedTestEvent), (scope, _) =>
        {
            _handlerScopes.Add(scope);
            return _handler.Object;
        });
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
    public async Task OnMessageReceived_When_HandlerFailsTransientlyThenSucceeds_Then_AcksWithoutDeadLettering()
    {
        // Arrange - e.g. a Postgres failover that outlasts EF's own retries; the next attempt succeeds.
        _handler.SetupSequence(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TestDbException("the database system is shutting down", isTransient: true))
            .Returns(Task.CompletedTask);
        var deliveringChannel = new Mock<IChannel>();
        var consumer = new AsyncEventingBasicConsumer(deliveringChannel.Object);
        using var bus = CreateBus(new FastForwardTimeProvider());

        // Act
        await bus.OnMessageReceived(consumer, Deliver(PaymentRequested(firstName: "Ada")));

        // Assert - before this change the reply was dead-lettered and the saga later timed out.
        _handler.Verify(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        _handlerScopes.Distinct().Count().ShouldBe(2); // a new DI scope, so a broken DbContext is not reused
        deliveringChannel.Verify(c => c.BasicAckAsync(1, false, It.IsAny<CancellationToken>()), Times.Once);
        deliveringChannel.Verify(c => c.BasicPublishAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(),
            It.IsAny<BasicProperties>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task OnMessageReceived_When_HandlerFailsNonTransiently_Then_DeadLettersAtOnce()
    {
        // Arrange - a poison message (here a constraint violation) fails the same way every time.
        _handler.Setup(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TestDbException("duplicate key value violates unique constraint", isTransient: false));
        var deliveringChannel = new Mock<IChannel>();
        var consumer = new AsyncEventingBasicConsumer(deliveringChannel.Object);
        using var bus = CreateBus(new FastForwardTimeProvider());

        // Act
        await bus.OnMessageReceived(consumer, Deliver(PaymentRequested(firstName: "Ada")));

        // Assert
        _handler.Verify(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()), Times.Once);
        deliveringChannel.Verify(c => c.BasicPublishAsync("mango.dlx", nameof(CardPaymentRequestedTestEvent), true,
            It.IsAny<BasicProperties>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()), Times.Once);
        deliveringChannel.Verify(c => c.BasicAckAsync(1, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task OnMessageReceived_When_StoppedDuringATransientFailuresRetryDelay_Then_NeitherAcksNorDeadLetters()
    {
        // Arrange - the first attempt fails transiently; the service stops while the retry waits (1 s).
        // As for a stop mid-handler, the unacked message is redelivered when the channel closes.
        Task? stopping = null;
        var deliveringChannel = new Mock<IChannel>();
        var consumer = new AsyncEventingBasicConsumer(deliveringChannel.Object);
        using var bus = CreateBus();
        _handler.Setup(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                stopping = Task.Run(async () =>
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(100));
                    await bus.StopAsync(CancellationToken.None);
                });
                throw new TestDbException("the database system is shutting down", isTransient: true);
            });

        // Act
        await bus.OnMessageReceived(consumer, Deliver(PaymentRequested(firstName: "Ada")));
        await stopping!;

        // Assert
        _handler.Verify(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()), Times.Once);
        deliveringChannel.Verify(c => c.BasicAckAsync(It.IsAny<ulong>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        deliveringChannel.Verify(c => c.BasicPublishAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(),
            It.IsAny<BasicProperties>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task OnMessageReceived_When_HandlerRetryCountIsZero_Then_DeadLettersATransientFailureAtOnce()
    {
        // Arrange - Polly refuses a retry strategy with no retries, so 0 must leave it out.
        _handler.Setup(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TestDbException("the database system is shutting down", isTransient: true));
        var deliveringChannel = new Mock<IChannel>();
        var consumer = new AsyncEventingBasicConsumer(deliveringChannel.Object);
        using var bus = CreateBus(new FastForwardTimeProvider(), handlerRetryCount: 0);

        // Act
        await bus.OnMessageReceived(consumer, Deliver(PaymentRequested(firstName: "Ada")));

        // Assert
        _handler.Verify(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()), Times.Once);
        deliveringChannel.Verify(c => c.BasicPublishAsync("mango.dlx", nameof(CardPaymentRequestedTestEvent), true,
            It.IsAny<BasicProperties>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task OnMessageReceived_When_HandlerKeepsFailingTransiently_Then_DeadLettersAfterHandlerRetryCountPlusOneAttempts()
    {
        // Arrange - quick attempts, so only the retry count bounds them.
        _handler.Setup(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TestDbException("the database system is shutting down", isTransient: true));
        var deliveringChannel = new Mock<IChannel>();
        var consumer = new AsyncEventingBasicConsumer(deliveringChannel.Object);
        using var bus = CreateBus(new FastForwardTimeProvider(), handlerRetryCount: 2);

        // Act
        await bus.OnMessageReceived(consumer, Deliver(PaymentRequested(firstName: "Ada")));

        // Assert
        _handler.Verify(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()), Times.Exactly(3));
        deliveringChannel.Verify(c => c.BasicPublishAsync("mango.dlx", nameof(CardPaymentRequestedTestEvent), true,
            It.IsAny<BasicProperties>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()), Times.Once);
        deliveringChannel.Verify(c => c.BasicAckAsync(1, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task OnMessageReceived_When_TransientFailuresOutlastTheRetryBudget_Then_StopsRetryingAndDeadLetters()
    {
        // Arrange - each attempt spends 50 s in EF's own retries before it fails. Unbounded, 7 such
        // attempts would hold this delivery (and the prefetched ones queued behind it) for about 7 minutes.
        var clock = new FastForwardTimeProvider();
        _handler.Setup(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                clock.Advance(TimeSpan.FromSeconds(50));
                throw new TestDbException("the database system is shutting down", isTransient: true);
            });
        var deliveringChannel = new Mock<IChannel>();
        var consumer = new AsyncEventingBasicConsumer(deliveringChannel.Object);
        using var bus = CreateBus(clock);

        // Act
        await bus.OnMessageReceived(consumer, Deliver(PaymentRequested(firstName: "Ada")));

        // Assert - attempts end at 50 s, 101 s and 153 s; no retry starts after the 2-minute budget.
        _handler.Verify(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()), Times.Exactly(3));
        deliveringChannel.Verify(c => c.BasicPublishAsync("mango.dlx", nameof(CardPaymentRequestedTestEvent), true,
            It.IsAny<BasicProperties>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()), Times.Once);
        deliveringChannel.Verify(c => c.BasicAckAsync(1, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task OnMessageReceived_When_TheNextRetryWouldStartPastTheBudget_Then_DeadLettersWithoutWaitingForIt()
    {
        // Arrange - quick attempts and a 10 s budget: after the waits of 1, 2 and 4 s the clock reads 7 s,
        // and the next wait (8 s) would start the fifth attempt at 15 s, past the budget.
        var clock = new FastForwardTimeProvider();
        _handler.Setup(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TestDbException("the database system is shutting down", isTransient: true));
        var deliveringChannel = new Mock<IChannel>();
        var consumer = new AsyncEventingBasicConsumer(deliveringChannel.Object);
        using var bus = CreateBus(clock, handlerRetryBudget: TimeSpan.FromSeconds(10));

        // Act
        await bus.OnMessageReceived(consumer, Deliver(PaymentRequested(firstName: "Ada")));

        // Assert - neither starts nor waits for a retry past the budget.
        _handler.Verify(h => h.HandleAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()), Times.Exactly(4));
        clock.GetElapsedTime(0).ShouldBe(TimeSpan.FromSeconds(7));
        deliveringChannel.Verify(c => c.BasicPublishAsync("mango.dlx", nameof(CardPaymentRequestedTestEvent), true,
            It.IsAny<BasicProperties>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    public static TheoryData<Exception, bool> HandlerFailures => new()
    {
        { new TestDbException("connection reset by peer", isTransient: true), true },
        // EF Core wraps the provider's error, e.g. in RetryLimitExceededException once its retries are spent.
        { new InvalidOperationException("Maximum number of retries (5) exceeded", new TestDbException("connection reset by peer", isTransient: true)), true },
        { new TimeoutException("The operation has timed out."), true },
        { new TestDbException("duplicate key value violates unique constraint", isTransient: false), false },
        { new InvalidOperationException("Payment gateway unavailable"), false },
    };

    [Theory]
    [MemberData(nameof(HandlerFailures))]
    public void IsTransientHandlerFailure_When_AHandlerFails_Then_OnlyTransientDatabaseErrorsAndTimeoutsAtAnyDepthCount(Exception failure, bool expected)
    {
        // Arrange - see HandlerFailures

        // Act
        var transient = RabbitMQEventBus.IsTransientHandlerFailure(failure);

        // Assert
        transient.ShouldBe(expected);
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

    private RabbitMQEventBus CreateBus(TimeProvider? timeProvider = null, int? handlerRetryCount = null, TimeSpan? handlerRetryBudget = null)
    {
        var rabbitMQInfo = new RabbitMQInfo();
        rabbitMQInfo.EventTypes.Add(("payments", typeof(CardPaymentRequestedTestEvent)));
        var options = new EventBusOptions { SubscriptionClientName = "payments-tests", DomainName = "mango" };
        if (handlerRetryCount is int retries)
        {
            options.HandlerRetryCount = retries;
        }

        if (handlerRetryBudget is TimeSpan budget)
        {
            options.HandlerRetryBudget = budget;
        }

        return new RabbitMQEventBus(
            _logger,
            _provider,
            Options.Create(options),
            Options.Create(new EventBusSubscriptionInfo()),
            Options.Create(rabbitMQInfo),
            new RabbitMQTelemetry(),
            timeProvider);
    }

    /// <summary>
    /// A clock that moves only when told to or when a timer is set: every timer fires at once and moves
    /// the clock on by its delay, so a retry's backoff takes no real time but still counts as time spent.
    /// </summary>
    private sealed class FastForwardTimeProvider : TimeProvider
    {
        private long _elapsedTicks;

        public void Advance(TimeSpan by) => Interlocked.Add(ref _elapsedTicks, by.Ticks);

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Interlocked.Read(ref _elapsedTicks);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime == Timeout.InfiniteTimeSpan)
            {
                return base.CreateTimer(callback, state, dueTime, period);
            }

            Advance(dueTime);
            return base.CreateTimer(callback, state, TimeSpan.Zero, period);
        }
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
