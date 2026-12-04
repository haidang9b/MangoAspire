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

    private OutboxTestDbContext CreateContext() => new(OutboxTestDbContext.Options(_databaseName));

    private async Task<int> CountRowsAsync()
    {
        await using var context = CreateContext();
        return await context.OutboxMessages.CountAsync();
    }
}
