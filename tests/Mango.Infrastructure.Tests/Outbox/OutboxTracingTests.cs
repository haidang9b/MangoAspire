using OpenTelemetry;
using OpenTelemetry.Trace;
using System.Diagnostics;

namespace Mango.Infrastructure.Tests.Outbox;

/// <summary>
/// The relay span under the OpenTelemetry SDK the services run (BUG-TRACE-001): its source is
/// registered by <c>AddOutbox</c>, and the SDK's default parent-based sampler decides it. Runs on
/// its own: an <see cref="ActivitySource"/> takes the highest sampling result of all listeners, so
/// another test's sample-everything listener would hide what the SDK decides, and this class's
/// throwing listener would break the relay spans other tests expect.
/// </summary>
[Collection(OpenTelemetrySdkCollection.Name)]
public class OutboxTracingTests
{
    private readonly string _databaseName = Guid.NewGuid().ToString();
    private readonly TestTimeProvider _clock = new(new DateTimeOffset(2026, 12, 6, 9, 0, 0, TimeSpan.Zero));
    private readonly Mock<IEventBus> _eventBus = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AddOutbox_When_HostBuildsATracerProvider_Then_ItRecordsTheRelaySpans(bool outboxRegisteredFirst)
    {
        // Arrange - the services build theirs in Mango.ServiceDefaults; without the source in it, the
        // relay span is never created and every publish starts a new trace. Registration order must
        // not matter.
        var recorded = new RecordingProcessor();
        var services = new ServiceCollection();
        if (outboxRegisteredFirst)
        {
            services.AddOutbox<OutboxTestDbContext>();
        }

        services.AddOpenTelemetry().WithTracing(tracing => tracing.AddProcessor(recorded));
        if (!outboxRegisteredFirst)
        {
            services.AddOutbox<OutboxTestDbContext>();
        }

        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<TracerProvider>();
        var probe = $"registration probe {Guid.NewGuid()}";

        // Act
        using (OutboxTelemetry.ActivitySource.StartActivity(probe))
        {
        }

        // Assert
        recorded.Ended.ShouldContain(probe);
    }

    [Fact]
    public async Task PublishPendingAsync_When_StoredParentWasNotSampled_Then_PublishesInAnUnrecordedSpanOfTheSameTrace()
    {
        // Arrange - an unsampled request (flags 00). The SDK's sampler records nothing for it but,
        // because the stored parent is remote, still creates the span, so the event bus injects the
        // same trace id instead of starting a new trace.
        using var tracerProvider = Sdk.CreateTracerProviderBuilder()
            .AddSource(OutboxTelemetry.ActivitySourceName)
            .Build();
        ActivityContext enqueuedIn;
        using (var request = new Activity("POST /api/carts/checkout").SetIdFormat(ActivityIdFormat.W3C).Start())
        {
            enqueuedIn = request.Context;
            await using var context = CreateContext();
            new DbContextOutbox(context, _clock).Enqueue(new OrderPlacedTestEvent(Guid.NewGuid(), "Ada"));
            await context.SaveChangesAsync();
        }

        Activity? publishedIn = null;
        _eventBus.Setup(b => b.PublishAsync(It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .Callback(() => publishedIn = Activity.Current)
            .Returns(Task.CompletedTask);

        // Act
        await using (var context = CreateContext())
        {
            await CreateProcessor(context).PublishPendingAsync(CancellationToken.None);
        }

        // Assert
        enqueuedIn.TraceFlags.HasFlag(ActivityTraceFlags.Recorded).ShouldBeFalse();
        publishedIn.ShouldNotBeNull();
        publishedIn.TraceId.ShouldBe(enqueuedIn.TraceId);
        publishedIn.ParentSpanId.ShouldBe(enqueuedIn.SpanId);
        publishedIn.Recorded.ShouldBeFalse();
    }

    [Theory]
    [InlineData(nameof(ActivityListener.Sample))]
    [InlineData(nameof(ActivityListener.ActivityStarted))]
    public async Task PublishPendingAsync_When_AListenerThrows_Then_PublishesAndRecordsTheOutcomeAsBefore(string throwingCallback)
    {
        // Arrange - a broken telemetry listener in the process. It used to end the pass after the
        // claim was saved, so the outcome was never recorded and repeated claims abandoned the row.
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == OutboxTelemetry.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => throwingCallback == nameof(ActivityListener.Sample)
                ? throw new InvalidOperationException("listener bug")
                : ActivitySamplingResult.AllDataAndRecorded,
            ActivityStarted = _ =>
            {
                if (throwingCallback == nameof(ActivityListener.ActivityStarted))
                {
                    throw new InvalidOperationException("listener bug");
                }
            }
        };
        ActivitySource.AddActivityListener(listener);
        using (new Activity("POST /api/carts/checkout").SetIdFormat(ActivityIdFormat.W3C).Start())
        {
            await using var context = CreateContext();
            new DbContextOutbox(context, _clock).Enqueue(new OrderPlacedTestEvent(Guid.NewGuid(), "Ada"));
            await context.SaveChangesAsync();
        }

        var published = false;
        Activity? publishedIn = null;
        _eventBus.Setup(b => b.PublishAsync(It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .Callback(() => (published, publishedIn) = (true, Activity.Current))
            .Returns(Task.CompletedTask);

        // Act
        await using (var context = CreateContext())
        {
            await CreateProcessor(context).PublishPendingAsync(CancellationToken.None);
        }

        // Assert - no span, and none left current: the publish runs exactly as before the fix.
        published.ShouldBeTrue();
        publishedIn.ShouldBeNull();
        await using var check = CreateContext();
        var row = await check.OutboxMessages.AsNoTracking().SingleAsync();
        row.State.ShouldBe(OutboxMessageState.Published);
        row.Attempts.ShouldBe(1);
    }

    private OutboxTestDbContext CreateContext() => new(OutboxTestDbContext.Options(_databaseName));

    private OutboxProcessor<OutboxTestDbContext> CreateProcessor(OutboxTestDbContext context) => new(
        context, _eventBus.Object, Options.Create(new OutboxOptions()), _clock,
        NullLogger<OutboxProcessor<OutboxTestDbContext>>.Instance);

    private sealed class RecordingProcessor : BaseProcessor<Activity>
    {
        private readonly List<string> _ended = [];

        public IReadOnlyList<string> Ended
        {
            get
            {
                lock (_ended)
                {
                    return [.. _ended];
                }
            }
        }

        public override void OnEnd(Activity data)
        {
            lock (_ended)
            {
                _ended.Add(data.OperationName);
            }
        }
    }
}

/// <summary>Runs after the parallel tests, on its own, so no other listener samples the outbox source meanwhile.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class OpenTelemetrySdkCollection
{
    public const string Name = "OpenTelemetry SDK";
}
