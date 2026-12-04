using Microsoft.EntityFrameworkCore.Diagnostics;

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
        _eventBus.Setup(b => b.PublishAsync(It.IsAny<object>()))
            .Callback<object>(_published.Add)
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
        _eventBus.Setup(b => b.PublishAsync(It.IsAny<object>()))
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
        _eventBus.SetupSequence(b => b.PublishAsync(It.IsAny<object>()))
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
        _eventBus.Verify(b => b.PublishAsync(It.IsAny<object>()), Times.Exactly(2));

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
        _eventBus.Setup(b => b.PublishAsync(It.IsAny<object>()))
            .ThrowsAsync(new InvalidOperationException("Broker unreachable"));
        await EnqueueAsync(new OrderPlacedTestEvent(Guid.NewGuid(), "Ada"));

        // Act
        for (var pass = 0; pass < 5; pass++)
        {
            await RunPassAsync();
            _clock.Advance(TimeSpan.FromMinutes(5));
        }

        // Assert
        _eventBus.Verify(b => b.PublishAsync(It.IsAny<object>()), Times.Exactly(3));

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
        _eventBus.Verify(b => b.PublishAsync(It.IsAny<object>()), Times.Never);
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
        _eventBus.Setup(b => b.PublishAsync(It.Is<object>(e => ((OrderPlacedTestEvent)e).CustomerName == "failed")))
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
