using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Diagnostics;

namespace Mango.Infrastructure.Tests.Outbox;

public class OutboxProcessorTests
{
    private readonly string _databaseName = Guid.NewGuid().ToString();
    private readonly TestTimeProvider _clock = new(new DateTimeOffset(2026, 12, 5, 9, 0, 0, TimeSpan.Zero));
    private readonly Mock<IEventBus> _eventBus = new();
    private readonly List<object> _published = [];
    private readonly OutboxOptions _options = new()
    {
        MaxAttempts = 3,
        RetryBaseDelay = TimeSpan.FromSeconds(10),
        RetryMaxDelay = TimeSpan.FromMinutes(1),
        ClaimDuration = TimeSpan.FromMinutes(2),
        PublishedRetention = TimeSpan.FromDays(1)
    };

    public OutboxProcessorTests()
    {
        _eventBus.Setup(b => b.PublishAsync(It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .Callback<object, CancellationToken>((e, _) => _published.Add(e))
            .Returns(Task.CompletedTask);
    }

    [Fact]
    public async Task PublishPendingAsync_When_MessagePending_Then_PublishesOriginalEventAndMarksPublished()
    {
        // Arrange
        var @event = new OrderPlacedTestEvent(Guid.NewGuid(), "Ada");
        await EnqueueAsync(@event);

        // Act
        var due = await RunPassAsync();

        // Assert
        due.ShouldBe(1);
        var published = _published.ShouldHaveSingleItem().ShouldBeOfType<OrderPlacedTestEvent>();
        published.Id.ShouldBe(@event.Id);
        published.CreationDate.ShouldBe(@event.CreationDate);
        published.OrderId.ShouldBe(@event.OrderId);
        published.CustomerName.ShouldBe("Ada");

        var row = await SingleRowAsync();
        row.State.ShouldBe(OutboxMessageState.Published);
        row.PublishedAt.ShouldBe(_clock.Now.UtcDateTime);
        row.Attempts.ShouldBe(1);
    }

    [Fact]
    public async Task PublishPendingAsync_When_BrokerDoesNotConfirm_Then_LeavesMessagePendingWithBackoff()
    {
        // Arrange - a nacked publish surfaces from the event bus as an exception.
        _eventBus.Setup(b => b.PublishAsync(It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Broker did not confirm the publish"));
        await EnqueueAsync(new OrderPlacedTestEvent(Guid.NewGuid(), "Ada"));

        // Act
        await RunPassAsync();

        // Assert
        var row = await SingleRowAsync();
        row.State.ShouldBe(OutboxMessageState.Pending);
        row.Attempts.ShouldBe(1);
        row.NextAttemptAt.ShouldBe(_clock.Now.UtcDateTime + TimeSpan.FromSeconds(10));
        row.LastError.ShouldNotBeNull();
        row.LastError.ShouldContain("Broker did not confirm the publish");
        row.PublishedAt.ShouldBeNull();
    }

    [Fact]
    public async Task PublishPendingAsync_When_RetryDelayElapses_Then_RetriesAndPublishes()
    {
        // Arrange
        var @event = new OrderPlacedTestEvent(Guid.NewGuid(), "Ada");
        _eventBus.SetupSequence(b => b.PublishAsync(It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Broker unreachable"))
            .Returns(Task.CompletedTask);
        await EnqueueAsync(@event);
        await RunPassAsync();

        // Act
        var dueBeforeDelay = await RunPassAsync();
        _clock.Advance(TimeSpan.FromSeconds(10));
        var dueAfterDelay = await RunPassAsync();

        // Assert
        dueBeforeDelay.ShouldBe(0);
        dueAfterDelay.ShouldBe(1);
        _eventBus.Verify(b => b.PublishAsync(It.IsAny<object>(), It.IsAny<CancellationToken>()), Times.Exactly(2));

        var row = await SingleRowAsync();
        row.Id.ShouldBe(@event.Id);
        row.State.ShouldBe(OutboxMessageState.Published);
        row.Attempts.ShouldBe(2);
        row.LastError.ShouldBeNull();
    }

    [Fact]
    public async Task PublishPendingAsync_When_MaxAttemptsReached_Then_MarksFailedAndStopsRetrying()
    {
        // Arrange
        _eventBus.Setup(b => b.PublishAsync(It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Broker unreachable"));
        await EnqueueAsync(new OrderPlacedTestEvent(Guid.NewGuid(), "Ada"));

        // Act
        for (var pass = 0; pass < 5; pass++)
        {
            await RunPassAsync();
            _clock.Advance(TimeSpan.FromMinutes(5));
        }

        // Assert
        _eventBus.Verify(b => b.PublishAsync(It.IsAny<object>(), It.IsAny<CancellationToken>()), Times.Exactly(3));

        var row = await SingleRowAsync();
        row.State.ShouldBe(OutboxMessageState.Failed);
        row.Attempts.ShouldBe(3);
    }

    [Fact]
    public async Task PublishPendingAsync_When_ClaimHeldByAnotherRelay_Then_SkipsUntilClaimExpires()
    {
        // Arrange - a relay claimed the row and crashed before recording the outcome.
        await EnqueueAsync(new OrderPlacedTestEvent(Guid.NewGuid(), "Ada"));
        await using (var crashed = CreateContext())
        {
            var row = await crashed.OutboxMessages.SingleAsync();
            row.Claim(_clock.Now.UtcDateTime, _options.ClaimDuration);
            await crashed.SaveChangesAsync();
        }

        // Act
        var dueWhileClaimed = await RunPassAsync();
        _clock.Advance(_options.ClaimDuration);
        var dueAfterExpiry = await RunPassAsync();

        // Assert
        dueWhileClaimed.ShouldBe(0);
        dueAfterExpiry.ShouldBe(1);
        _published.ShouldHaveSingleItem();
        (await SingleRowAsync()).State.ShouldBe(OutboxMessageState.Published);
    }

    [Fact]
    public async Task PublishPendingAsync_When_AnotherRelayClaimsFirst_Then_DoesNotPublish()
    {
        // Arrange - another instance claims the row between this relay's read and its claim.
        await EnqueueAsync(new OrderPlacedTestEvent(Guid.NewGuid(), "Ada"));
        var rival = new BeforeFirstSaveInterceptor(async () =>
        {
            await using var other = CreateContext();
            var row = await other.OutboxMessages.SingleAsync();
            row.Claim(_clock.Now.UtcDateTime, _options.ClaimDuration);
            await other.SaveChangesAsync();
        });

        // Act
        await using (var context = CreateContext(rival))
        {
            await CreateProcessor(context).PublishPendingAsync(CancellationToken.None);
        }

        // Assert
        _eventBus.Verify(b => b.PublishAsync(It.IsAny<object>(), It.IsAny<CancellationToken>()), Times.Never);
        (await SingleRowAsync()).State.ShouldBe(OutboxMessageState.InProgress);
    }

    [Fact]
    public async Task PruneAsync_When_PublishedRowsOutliveRetention_Then_DeletesOnlyThose()
    {
        // Arrange
        var expired = new OrderPlacedTestEvent(Guid.NewGuid(), "expired");
        var failed = new OrderPlacedTestEvent(Guid.NewGuid(), "failed");
        await EnqueueAsync(expired);
        await EnqueueAsync(failed);
        _eventBus.Setup(b => b.PublishAsync(It.Is<object>(e => ((OrderPlacedTestEvent)e).CustomerName == "failed"), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Broker unreachable"));
        for (var pass = 0; pass < _options.MaxAttempts; pass++)
        {
            await RunPassAsync();
            _clock.Advance(TimeSpan.FromMinutes(5));
        }

        _clock.Advance(_options.PublishedRetention);
        var recent = new OrderPlacedTestEvent(Guid.NewGuid(), "recent");
        await EnqueueAsync(recent);
        await RunPassAsync();

        // Act
        int pruned;
        await using (var context = CreateContext())
        {
            pruned = await CreateProcessor(context).PruneAsync(CancellationToken.None);
        }

        // Assert
        pruned.ShouldBe(1);
        await using var check = CreateContext();
        var remaining = await check.OutboxMessages.ToDictionaryAsync(m => m.Id, m => m.State);
        remaining.Keys.ShouldNotContain(expired.Id);
        remaining[failed.Id].ShouldBe(OutboxMessageState.Failed);
        remaining[recent.Id].ShouldBe(OutboxMessageState.Published);
    }

    [Fact]
    public async Task PublishPendingAsync_When_ClaimsNeverReportAnOutcome_Then_MarksFailedAfterMaxAttempts()
    {
        // Arrange - a poison row: every relay that claims it crashes before recording an outcome.
        await EnqueueAsync(new OrderPlacedTestEvent(Guid.NewGuid(), "poison"));
        for (var crash = 0; crash < _options.MaxAttempts; crash++)
        {
            await using var crashed = CreateContext();
            var row = await crashed.OutboxMessages.SingleAsync();
            row.Claim(_clock.Now.UtcDateTime, _options.ClaimDuration);
            await crashed.SaveChangesAsync();
            _clock.Advance(_options.ClaimDuration);
        }

        // Act
        await RunPassAsync();

        // Assert
        _eventBus.Verify(b => b.PublishAsync(It.IsAny<object>(), It.IsAny<CancellationToken>()), Times.Never);
        var failed = await SingleRowAsync();
        failed.State.ShouldBe(OutboxMessageState.Failed);
        failed.Attempts.ShouldBe(_options.MaxAttempts);
        failed.LastError.ShouldNotBeNull();
        failed.LastError.ShouldContain("without an outcome");
    }

    [Fact]
    public async Task PublishPendingAsync_When_BrokerNeverConfirms_Then_CancelsThePublishAndRetriesLater()
    {
        // Arrange - the bus waits for a confirm that never comes, until its token is cancelled.
        _options.PublishTimeout = TimeSpan.FromMilliseconds(200);
        _eventBus.Setup(b => b.PublishAsync(It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .Returns<object, CancellationToken>((_, token) => Task.Delay(Timeout.Infinite, token));
        await EnqueueAsync(new OrderPlacedTestEvent(Guid.NewGuid(), "Ada"));

        // Act
        await RunPassAsync().WaitAsync(TimeSpan.FromSeconds(10));

        // Assert
        var row = await SingleRowAsync();
        row.State.ShouldBe(OutboxMessageState.Pending);
        row.Attempts.ShouldBe(1);
        row.LastError.ShouldNotBeNull();
        row.LastError.ShouldContain("timed out");
    }

    [Fact]
    public async Task PruneAsync_When_FailedRowOutlivesContentRetention_Then_ClearsPayloadAndKeepsMetadata()
    {
        // Arrange
        _options.MaxAttempts = 1;
        _options.FailedContentRetention = TimeSpan.FromDays(7);
        _eventBus.Setup(b => b.PublishAsync(It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Broker unreachable"));
        var old = new OrderPlacedTestEvent(Guid.NewGuid(), "old");
        await EnqueueAsync(old);
        await RunPassAsync();

        _clock.Advance(TimeSpan.FromDays(7) + TimeSpan.FromMinutes(1));
        var recent = new OrderPlacedTestEvent(Guid.NewGuid(), "recent");
        await EnqueueAsync(recent);
        await RunPassAsync();

        // Act
        await using (var context = CreateContext())
        {
            await CreateProcessor(context).PruneAsync(CancellationToken.None);
        }

        // Assert
        await using var check = CreateContext();
        var redacted = await check.OutboxMessages.SingleAsync(m => m.Id == old.Id);
        redacted.State.ShouldBe(OutboxMessageState.Failed);
        redacted.Content.ShouldBeNull();
        redacted.EventType.ShouldContain(nameof(OrderPlacedTestEvent));
        redacted.LastError.ShouldNotBeNull();
        redacted.Attempts.ShouldBe(1);
        (await check.OutboxMessages.SingleAsync(m => m.Id == recent.Id)).Content.ShouldNotBeNull();
    }

    [Fact]
    public async Task PublishPendingAsync_When_NoQueueIsBound_Then_StaysPendingPastMaxAttemptsAtTheLongestDelay()
    {
        // Arrange - the consumer has not bound its queue for longer than MaxAttempts would allow.
        // Counting these attempts made a saga command Failed, and nothing re-sends Failed rows.
        _eventBus.Setup(b => b.PublishAsync(It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new UnroutableEventException(nameof(OrderPlacedTestEvent), "orders-domain.events"));
        var @event = new OrderPlacedTestEvent(Guid.NewGuid(), "Ada");
        await EnqueueAsync(@event);

        // Act
        for (var pass = 0; pass < _options.MaxAttempts + 2; pass++)
        {
            await RunPassAsync();
            _clock.Advance(_options.RetryMaxDelay);
        }

        // Assert
        _eventBus.Verify(b => b.PublishAsync(It.IsAny<object>(), It.IsAny<CancellationToken>()), Times.Exactly(_options.MaxAttempts + 2));
        var row = await SingleRowAsync();
        row.State.ShouldBe(OutboxMessageState.Pending);
        row.Attempts.ShouldBe(0);
        row.NextAttemptAt.ShouldBe(_clock.Now.UtcDateTime);
        row.LastError.ShouldNotBeNull();
        row.LastError.ShouldContain("not routed");

        // ...and it goes out as soon as the queue exists.
        _eventBus.Setup(b => b.PublishAsync(It.IsAny<object>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        await RunPassAsync();
        (await SingleRowAsync()).State.ShouldBe(OutboxMessageState.Published);
    }

    [Fact]
    public async Task PublishPendingAsync_When_RowCarriesTraceContext_Then_PublishesInAChildOfTheEnqueuingSpan()
    {
        // Arrange - BUG-TRACE-001: the event bus's publish span is a child of whatever is current, so
        // this parent is what carries the checkout's trace to the consumer.
        using var listener = ListenToRelaySpans([]);
        var @event = new OrderPlacedTestEvent(Guid.NewGuid(), "Ada");
        var enqueuedIn = await EnqueueInsideRequestAsync(@event);
        Activity? publishedIn = null;
        _eventBus.Setup(b => b.PublishAsync(It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .Callback(() => publishedIn = Activity.Current)
            .Returns(Task.CompletedTask);

        // Act
        await RunPassAsync();

        // Assert
        publishedIn.ShouldNotBeNull();
        publishedIn.Source.Name.ShouldBe(OutboxTelemetry.ActivitySourceName);
        publishedIn.OperationName.ShouldBe("OrderPlacedTestEvent outbox relay");
        publishedIn.Kind.ShouldBe(ActivityKind.Internal);
        publishedIn.TraceId.ShouldBe(enqueuedIn.TraceId);
        publishedIn.ParentSpanId.ShouldBe(enqueuedIn.SpanId);
        publishedIn.HasRemoteParent.ShouldBeTrue();
        publishedIn.GetTagItem("messaging.message.id").ShouldBe(@event.Id.ToString());
        publishedIn.GetTagItem("mango.outbox.attempt").ShouldBe(1);
        string.Join(" | ", publishedIn.TagObjects.Select(t => $"{t.Key}={t.Value}")).ShouldNotContain("Ada"); // never the payload
        publishedIn.IsStopped.ShouldBeTrue();
        (await SingleRowAsync()).State.ShouldBe(OutboxMessageState.Published);
    }

    [Fact]
    public async Task PublishPendingAsync_When_RowHasNoTraceContext_Then_PublishesOutsideAnyRelaySpanAsBefore()
    {
        // Arrange - a row written before the migration, or outside any span.
        using var listener = ListenToRelaySpans([]);
        await EnqueueAsync(new OrderPlacedTestEvent(Guid.NewGuid(), "Ada"));
        var published = false;
        Activity? publishedIn = null;
        _eventBus.Setup(b => b.PublishAsync(It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .Callback(() => (published, publishedIn) = (true, Activity.Current))
            .Returns(Task.CompletedTask);

        // Act
        await RunPassAsync();

        // Assert
        published.ShouldBeTrue();
        publishedIn.ShouldBeNull();
        var row = await SingleRowAsync();
        row.TraceParent.ShouldBeNull();
        row.State.ShouldBe(OutboxMessageState.Published);
    }

    [Theory]
    [InlineData("not-a-traceparent")]
    [InlineData("00-00000000000000000000000000000000-0000000000000000-01")]
    public async Task PublishPendingAsync_When_StoredTraceparentDoesNotParse_Then_PublishesOutsideAnyRelaySpan(string traceParent)
    {
        // Arrange
        using var listener = ListenToRelaySpans([]);
        await EnqueueInsideRequestAsync(new OrderPlacedTestEvent(Guid.NewGuid(), "Ada"));
        await using (var context = CreateContext())
        {
            var stored = await context.OutboxMessages.SingleAsync();
            context.Entry(stored).Property(m => m.TraceParent).CurrentValue = traceParent;
            await context.SaveChangesAsync();
        }

        var published = false;
        Activity? publishedIn = null;
        _eventBus.Setup(b => b.PublishAsync(It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .Callback(() => (published, publishedIn) = (true, Activity.Current))
            .Returns(Task.CompletedTask);

        // Act
        await RunPassAsync();

        // Assert
        published.ShouldBeTrue();
        publishedIn.ShouldBeNull();
        (await SingleRowAsync()).State.ShouldBe(OutboxMessageState.Published);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PublishPendingAsync_When_PublishFailsUnderStoredTraceContext_Then_RelaySpanEndsWithErrorAndRowIsRetried(bool unroutable)
    {
        // Arrange - the failed attempt shows up in the checkout's own trace. An unroutable event (no
        // queue bound yet) is retried at the longest delay, a broker failure with backoff.
        List<Activity> stopped = [];
        using var listener = ListenToRelaySpans(stopped);
        Exception failure = unroutable
            ? new UnroutableEventException(nameof(OrderPlacedTestEvent), "mango")
            : new InvalidOperationException("Broker unreachable");
        _eventBus.Setup(b => b.PublishAsync(It.IsAny<object>(), It.IsAny<CancellationToken>())).ThrowsAsync(failure);
        var enqueuedIn = await EnqueueInsideRequestAsync(new OrderPlacedTestEvent(Guid.NewGuid(), "Ada"));

        // Act
        await RunPassAsync();

        // Assert
        var span = SingleSpanOf(stopped, enqueuedIn.TraceId);
        span.Status.ShouldBe(ActivityStatusCode.Error);
        span.GetTagItem("exception.type").ShouldBe(failure.GetType().FullName);
        var row = await SingleRowAsync();
        row.State.ShouldBe(OutboxMessageState.Pending);
        row.NextAttemptAt.ShouldBe(_clock.Now.UtcDateTime + (unroutable ? _options.RetryMaxDelay : TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task PublishPendingAsync_When_TheRelayStopsMidPublish_Then_RelaySpanIsNotMarkedError()
    {
        // Arrange - a shutdown is not a failed publish; the checkout's trace stays clean.
        List<Activity> stopped = [];
        using var listener = ListenToRelaySpans(stopped);
        using var stopping = new CancellationTokenSource();
        _eventBus.Setup(b => b.PublishAsync(It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .Returns<object, CancellationToken>(async (_, token) =>
            {
                await stopping.CancelAsync();
                token.ThrowIfCancellationRequested();
            });
        var enqueuedIn = await EnqueueInsideRequestAsync(new OrderPlacedTestEvent(Guid.NewGuid(), "Ada"));

        // Act
        await using (var context = CreateContext())
        {
            await CreateProcessor(context).PublishPendingAsync(stopping.Token);
        }

        // Assert
        var span = SingleSpanOf(stopped, enqueuedIn.TraceId);
        span.Status.ShouldBe(ActivityStatusCode.Unset);
        span.GetTagItem("exception.type").ShouldBeNull();
        (await SingleRowAsync()).State.ShouldBe(OutboxMessageState.Pending);
    }

    [Fact]
    public async Task PublishPendingAsync_When_BatchMixesRowsWithAndWithoutContext_Then_OnlyTheFirstPublishRunsInItsTrace()
    {
        // Arrange - the relay span must end with its publish: neither the next row's publish nor any
        // outcome save may run inside the previous row's trace.
        using var listener = ListenToRelaySpans([]);
        var enqueuedIn = await EnqueueInsideRequestAsync(new OrderPlacedTestEvent(Guid.NewGuid(), "Ada"));
        _clock.Advance(TimeSpan.FromSeconds(1));
        await EnqueueAsync(new OrderPlacedTestEvent(Guid.NewGuid(), "Grace"));
        List<Activity?> publishedIn = [];
        _eventBus.Setup(b => b.PublishAsync(It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .Callback(() => publishedIn.Add(Activity.Current))
            .Returns(Task.CompletedTask);
        var saves = new CurrentActivityOnSaveInterceptor();

        // Act
        await using (var context = CreateContext(saves))
        {
            await CreateProcessor(context).PublishPendingAsync(CancellationToken.None);
        }

        // Assert
        publishedIn.Count.ShouldBe(2);
        publishedIn[0].ShouldNotBeNull();
        publishedIn[0]!.TraceId.ShouldBe(enqueuedIn.TraceId);
        publishedIn[1].ShouldBeNull();
        saves.CurrentAtEachSave.Count.ShouldBe(4); // claim and outcome, per row
        saves.CurrentAtEachSave.ShouldAllBe(current => current == null);
    }

    [Fact]
    public void RetryDelay_When_AttemptsGrow_Then_DoublesUpToTheCap()
    {
        // Arrange
        var options = new OutboxOptions { RetryBaseDelay = TimeSpan.FromSeconds(1), RetryMaxDelay = TimeSpan.FromSeconds(30) };

        // Act
        var delays = Enumerable.Range(1, 7).Select(options.RetryDelay).ToList();

        // Assert
        delays.ShouldBe(
        [
            TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8),
            TimeSpan.FromSeconds(16), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30)
        ]);
    }

    private OutboxTestDbContext CreateContext(params IInterceptor[] interceptors)
        => new(OutboxTestDbContext.Options(_databaseName, interceptors));

    private OutboxProcessor<OutboxTestDbContext> CreateProcessor(OutboxTestDbContext context)
        => new(context, _eventBus.Object, Options.Create(_options), _clock, NullLogger<OutboxProcessor<OutboxTestDbContext>>.Instance);

    private async Task EnqueueAsync(IntegrationEvent @event)
    {
        await using var context = CreateContext();
        new DbContextOutbox(context, _clock).Enqueue(@event);
        await context.SaveChangesAsync();
    }

    /// <summary>Enqueues inside a sampled W3C span standing in for the checkout request; returns its context.</summary>
    private async Task<ActivityContext> EnqueueInsideRequestAsync(IntegrationEvent @event)
    {
        using var request = new Activity("POST /api/carts/checkout").SetIdFormat(ActivityIdFormat.W3C);
        request.ActivityTraceFlags = ActivityTraceFlags.Recorded;
        request.Start();
        await EnqueueAsync(@event);
        return request.Context;
    }

    /// <summary>
    /// Samples the relay's source, as the services' tracer provider does, and collects its stopped
    /// spans. Listeners are process-wide, so a test filters what it collects by its own trace id.
    /// </summary>
    private static ActivityListener ListenToRelaySpans(List<Activity> stopped)
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == OutboxTelemetry.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                lock (stopped)
                {
                    stopped.Add(activity);
                }
            }
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    private static Activity SingleSpanOf(List<Activity> stopped, ActivityTraceId traceId)
    {
        lock (stopped)
        {
            return stopped.Where(a => a.TraceId == traceId).ShouldHaveSingleItem();
        }
    }

    /// <summary>Records <see cref="Activity.Current"/> as each save starts.</summary>
    private sealed class CurrentActivityOnSaveInterceptor : SaveChangesInterceptor
    {
        public List<Activity?> CurrentAtEachSave { get; } = [];

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            CurrentAtEachSave.Add(Activity.Current);
            return ValueTask.FromResult(result);
        }
    }

    private async Task<int> RunPassAsync()
    {
        await using var context = CreateContext();
        return await CreateProcessor(context).PublishPendingAsync(CancellationToken.None);
    }

    private async Task<OutboxMessage> SingleRowAsync()
    {
        await using var context = CreateContext();
        return await context.OutboxMessages.AsNoTracking().SingleAsync();
    }

    /// <summary>Runs an action once, just before the first save of the context it is attached to.</summary>
    private sealed class BeforeFirstSaveInterceptor(Func<Task> action) : SaveChangesInterceptor
    {
        private bool _ran;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!_ran)
            {
                _ran = true;
                await action();
            }

            return result;
        }
    }
}
