using Mango.Core.Domain;
using Mango.Infrastructure.Behaviors;
using Mango.Infrastructure.Tests.Outbox;

namespace Mango.Infrastructure.Tests.Behaviors;

public class TxBehaviorTests
{
    private readonly string _databaseName = Guid.NewGuid().ToString();
    private readonly Guid _productId = Guid.NewGuid();

    [Fact]
    public async Task HandleAsync_When_ExecutionStrategyRetriesAFailedAttempt_Then_RetryStartsWithACleanChangeTracker()
    {
        // Arrange - the first attempt reserves stock and enqueues an event, then fails transiently;
        // the database rolled it back. Without a cleared tracker the retry re-read the already
        // decremented product (identity resolution) and saved the first attempt's outbox row too.
        await using (var seed = new BehaviorTestDbContext(BehaviorTestDbContext.RetryingOptions(_databaseName)))
        {
            seed.Products.Add(new TestProduct { Id = _productId, Stock = 10 });
            await seed.SaveChangesAsync();
        }

        await using var context = new BehaviorTestDbContext(BehaviorTestDbContext.RetryingOptions(_databaseName));
        var behavior = new TxBehavior<ReserveCommand, ResultModel<bool>>(context, NullLogger<TxBehavior<ReserveCommand, ResultModel<bool>>>.Instance);
        var attempts = 0;

        // Act
        await behavior.HandleAsync(new ReserveCommand(), async () =>
        {
            attempts++;
            var product = await context.Products.SingleAsync(p => p.Id == _productId);
            product.Stock -= 4;
            new DbContextOutbox(context).Enqueue(new OrderPlacedTestEvent(Guid.NewGuid(), $"attempt {attempts}"));

            if (attempts == 1)
            {
                throw new TransientTestException();
            }

            await context.SaveChangesAsync();
            return ResultModel<bool>.Create(true);
        }, CancellationToken.None);

        // Assert
        attempts.ShouldBe(2);
        await using var check = new BehaviorTestDbContext(BehaviorTestDbContext.RetryingOptions(_databaseName));
        (await check.Products.SingleAsync()).Stock.ShouldBe(6);
        var row = await check.Set<OutboxMessage>().SingleAsync();
        row.Deserialize().ShouldBeOfType<OrderPlacedTestEvent>().CustomerName.ShouldBe("attempt 2");
    }

    [Fact]
    public async Task HandleAsync_When_CancelledDuringATransientFailure_Then_TheStrategyStopsRetrying()
    {
        // Arrange - REFACTOR-CONFIG-001: the request's token reaches the execution strategy, so a
        // shutdown is not held up by the retry delay (up to 10 s with EnableRetryOnFailure).
        await using var context = new BehaviorTestDbContext(BehaviorTestDbContext.RetryingOptions(_databaseName));
        var behavior = new TxBehavior<ReserveCommand, ResultModel<bool>>(context, NullLogger<TxBehavior<ReserveCommand, ResultModel<bool>>>.Instance);
        using var stopping = new CancellationTokenSource();
        var attempts = 0;

        // Act
        await Should.ThrowAsync<OperationCanceledException>(() => behavior.HandleAsync(new ReserveCommand(), async () =>
        {
            attempts++;
            await stopping.CancelAsync();
            throw new TransientTestException();
        }, stopping.Token));

        // Assert
        attempts.ShouldBe(1);
    }

    public sealed class ReserveCommand : ICommand<bool>;
}
