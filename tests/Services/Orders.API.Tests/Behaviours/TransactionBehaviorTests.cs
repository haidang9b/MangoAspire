using Mango.Core.Domain;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Orders.API.Behaviours;

namespace Orders.API.Tests.Behaviours;

public class TransactionBehaviorTests
{
    [Fact]
    public async Task HandleAsync_When_ExecutionStrategyRetriesAFailedAttempt_Then_OnlyTheRetrysEventIsSaved()
    {
        // Arrange - the first attempt enqueues OrderCreatedEvent, then fails transiently. Without a
        // cleared tracker its Added outbox row stayed beside the retry's and both were published.
        var options = new DbContextOptionsBuilder<OrdersDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .ReplaceService<IExecutionStrategyFactory, RetryOnceExecutionStrategyFactory>()
            .Options;
        await using var context = new OrdersDbContext(options);
        var behavior = new TransactionBehavior<CreateTestCommand, ResultModel<bool>>(
            context, NullLogger<TransactionBehavior<CreateTestCommand, ResultModel<bool>>>.Instance);
        var attempts = 0;
        var orderId = Guid.NewGuid();

        // Act
        await behavior.HandleAsync(new CreateTestCommand(), async () =>
        {
            attempts++;
            new DbContextOutbox(context).Enqueue(new OrderCreatedEvent(Guid.NewGuid(), orderId));

            if (attempts == 1)
            {
                throw new TransientTestException();
            }

            await context.SaveChangesAsync();
            return ResultModel<bool>.Create(true);
        }, CancellationToken.None);

        // Assert
        attempts.ShouldBe(2);
        (await context.Set<OutboxMessage>().AsNoTracking().CountAsync()).ShouldBe(1);
    }

    public sealed class CreateTestCommand : ICommand<bool>;

    private sealed class TransientTestException : Exception;

    /// <summary>Like Npgsql's retrying strategy, cut down to one retry on <see cref="TransientTestException"/>.</summary>
    private sealed class RetryOnceExecutionStrategyFactory(ExecutionStrategyDependencies dependencies) : IExecutionStrategyFactory
    {
        public IExecutionStrategy Create() => new RetryOnce(dependencies.CurrentContext.Context);

        private sealed class RetryOnce(DbContext context) : IExecutionStrategy
        {
            public bool RetriesOnFailure => true;

            public TResult Execute<TState, TResult>(
                TState state,
                Func<DbContext, TState, TResult> operation,
                Func<DbContext, TState, ExecutionResult<TResult>>? verifySucceeded)
            {
                try
                {
                    return operation(context, state);
                }
                catch (TransientTestException)
                {
                    return operation(context, state);
                }
            }

            public async Task<TResult> ExecuteAsync<TState, TResult>(
                TState state,
                Func<DbContext, TState, CancellationToken, Task<TResult>> operation,
                Func<DbContext, TState, CancellationToken, Task<ExecutionResult<TResult>>>? verifySucceeded,
                CancellationToken cancellationToken = default)
            {
                try
                {
                    return await operation(context, state, cancellationToken);
                }
                catch (TransientTestException)
                {
                    return await operation(context, state, cancellationToken);
                }
            }
        }
    }
}
