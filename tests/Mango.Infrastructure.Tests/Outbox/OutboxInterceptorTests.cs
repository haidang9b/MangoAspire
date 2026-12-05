using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Mango.Infrastructure.Tests.Outbox;

public class OutboxInterceptorTests
{
    private readonly string _databaseName = Guid.NewGuid().ToString();
    private readonly OutboxSignal _signal = new();

    [Fact]
    public async Task SavedChangesAsync_When_OutboxMessageWritten_Then_WakesRelay()
    {
        // Arrange
        await using var context = CreateContext(new OutboxInterceptor(_signal));
        context.Orders.Add(new TestOrder { Id = Guid.NewGuid(), Name = "order" });
        new DbContextOutbox(context).Enqueue(new OrderPlacedTestEvent(Guid.NewGuid(), "Ada"));

        // Act
        await context.SaveChangesAsync();

        // Assert
        (await _signal.WaitAsync(TimeSpan.Zero, CancellationToken.None)).ShouldBeTrue();
    }

    [Fact]
    public async Task SavedChangesAsync_When_NoOutboxMessageWritten_Then_DoesNotWakeRelay()
    {
        // Arrange
        await using var context = CreateContext(new OutboxInterceptor(_signal));
        context.Orders.Add(new TestOrder { Id = Guid.NewGuid(), Name = "order" });

        // Act
        await context.SaveChangesAsync();

        // Assert
        (await _signal.WaitAsync(TimeSpan.Zero, CancellationToken.None)).ShouldBeFalse();
    }

    [Fact]
    public async Task SaveChangesAsync_When_SaveFails_Then_DoesNotWakeRelayAndWritesNothing()
    {
        // Arrange
        await using var context = CreateContext(new OutboxInterceptor(_signal), new FailingSaveInterceptor());
        context.Orders.Add(new TestOrder { Id = Guid.NewGuid(), Name = "order" });
        new DbContextOutbox(context).Enqueue(new OrderPlacedTestEvent(Guid.NewGuid(), "Ada"));

        // Act
        await Should.ThrowAsync<InvalidOperationException>(() => context.SaveChangesAsync());

        // Assert
        (await _signal.WaitAsync(TimeSpan.Zero, CancellationToken.None)).ShouldBeFalse();
        await using var check = CreateContext();
        (await check.OutboxMessages.CountAsync()).ShouldBe(0);
        (await check.Orders.CountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task WaitAsync_When_NotifiedManyTimes_Then_WakesOnce()
    {
        // Arrange
        _signal.Notify();
        _signal.Notify();

        // Act
        var first = await _signal.WaitAsync(TimeSpan.Zero, CancellationToken.None);
        var second = await _signal.WaitAsync(TimeSpan.Zero, CancellationToken.None);

        // Assert
        first.ShouldBeTrue();
        second.ShouldBeFalse();
    }

    private OutboxTestDbContext CreateContext(params IInterceptor[] interceptors)
        => new(OutboxTestDbContext.Options(_databaseName, interceptors));

    private sealed class FailingSaveInterceptor : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Database unavailable");
    }
}
