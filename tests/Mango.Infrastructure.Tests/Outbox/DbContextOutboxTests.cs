using System.Diagnostics;

namespace Mango.Infrastructure.Tests.Outbox;

public class DbContextOutboxTests
{
    private readonly string _databaseName = Guid.NewGuid().ToString();

    [Fact]
    public async Task Enqueue_When_CallerSaves_Then_WritesPendingRowWithTheEventId()
    {
        // Arrange
        var now = new DateTimeOffset(2026, 12, 5, 9, 0, 0, TimeSpan.Zero);
        var @event = new OrderPlacedTestEvent(Guid.NewGuid(), "Ada");
        await using var context = CreateContext();
        var outbox = new DbContextOutbox(context, new TestTimeProvider(now));

        // Act
        outbox.Enqueue(@event);
        var countBeforeSave = await CountRowsAsync();
        await context.SaveChangesAsync();

        // Assert
        countBeforeSave.ShouldBe(0);

        await using var check = CreateContext();
        var row = await check.OutboxMessages.SingleAsync();
        row.Id.ShouldBe(@event.Id);
        row.State.ShouldBe(OutboxMessageState.Pending);
        row.EventType.ShouldBe("Mango.Infrastructure.Tests.Outbox.OrderPlacedTestEvent, Mango.Infrastructure.Tests");
        row.CreatedAt.ShouldBe(now.UtcDateTime);
        row.NextAttemptAt.ShouldBe(now.UtcDateTime);
        row.Attempts.ShouldBe(0);
        row.Deserialize().ShouldBe(@event);
    }

    [Fact]
    public async Task Enqueue_When_AnActivityIsCurrent_Then_StoresItsTraceContextWithTheRow()
    {
        // Arrange - BUG-TRACE-001: the request (or consumed message) the handler runs in.
        var @event = new OrderPlacedTestEvent(Guid.NewGuid(), "Ada");
        await using var context = CreateContext();
        var outbox = new DbContextOutbox(context);
        using var request = new Activity("POST /api/carts/checkout").SetIdFormat(ActivityIdFormat.W3C);
        request.TraceStateString = "mango=checkout";
        request.Start();

        // Act
        outbox.Enqueue(@event);
        await context.SaveChangesAsync();

        // Assert
        await using var check = CreateContext();
        var row = await check.OutboxMessages.SingleAsync();
        row.TraceParent.ShouldNotBeNull();
        row.TraceParent.ShouldBe(request.Id);
        row.TraceState.ShouldBe("mango=checkout");
    }

    [Fact]
    public async Task Enqueue_When_SameEventEnqueuedTwiceBeforeSaving_Then_WritesOneRow()
    {
        // Arrange
        var @event = new OrderPlacedTestEvent(Guid.NewGuid(), "Ada");
        await using var context = CreateContext();
        var outbox = new DbContextOutbox(context);

        // Act
        outbox.Enqueue(@event);
        outbox.Enqueue(@event);
        await outbox.EnqueueAsync(@event);
        await context.SaveChangesAsync();

        // Assert
        (await CountRowsAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task EnqueueAsync_When_ReplayedHandlerResendsAStoredEvent_Then_SkipsItAndLeavesTheRowAlone()
    {
        // Arrange - a deterministic command Id: the first run's row is already stored and Published.
        var @event = new OrderPlacedTestEvent(Guid.NewGuid(), "Ada");
        await using (var first = CreateContext())
        {
            new DbContextOutbox(first).Enqueue(@event);
            await first.SaveChangesAsync();
        }

        await using (var relay = CreateContext())
        {
            (await relay.OutboxMessages.SingleAsync()).MarkPublished(DateTime.UtcNow);
            await relay.SaveChangesAsync();
        }

        // Act - the replay runs in a fresh unit of work.
        await using (var replay = CreateContext())
        {
            await new DbContextOutbox(replay).EnqueueAsync(@event with { CustomerName = "changed" });
            await replay.SaveChangesAsync();
        }

        // Assert - no duplicate-key failure, no second publish, and the Published row is untouched.
        await using var check = CreateContext();
        var row = await check.OutboxMessages.SingleAsync();
        row.State.ShouldBe(OutboxMessageState.Published);
        row.Deserialize().ShouldBeOfType<OrderPlacedTestEvent>().CustomerName.ShouldBe("Ada");
    }

    [Fact]
    public async Task EnqueueAsync_When_EventNotStored_Then_AddsIt()
    {
        // Arrange
        var @event = new OrderPlacedTestEvent(Guid.NewGuid(), "Ada");
        await using var context = CreateContext();

        // Act
        await new DbContextOutbox(context).EnqueueAsync(@event);
        await context.SaveChangesAsync();

        // Assert
        (await CountRowsAsync()).ShouldBe(1);
    }

    private OutboxTestDbContext CreateContext() => new(OutboxTestDbContext.Options(_databaseName));

    private async Task<int> CountRowsAsync()
    {
        await using var context = CreateContext();
        return await context.OutboxMessages.CountAsync();
    }
}
