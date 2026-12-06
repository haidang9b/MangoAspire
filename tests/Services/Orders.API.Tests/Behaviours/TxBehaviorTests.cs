using Mango.Core.Domain;
using Mango.Infrastructure;
using Mango.Infrastructure.Behaviors;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace Orders.API.Tests.Behaviours;

/// <summary>
/// Orders commands run through the shared <see cref="TxBehavior{TRequest, TResponse}"/> since
/// REFACTOR-VSA-001 folded Orders' own TransactionBehavior into it; these cases moved with it.
/// </summary>
public class TxBehaviorTests
{
    private const string PaymentToken = "tok_do-not-log-0001";
    private const string Email = "do-not-log@example.com";

    [Fact]
    public async Task HandleAsync_When_CommandRuns_Then_LogsTypeNameButNoRequestBody()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<OrdersDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        await using var dbContext = new OrdersDbContext(options);

        // An ambient transaction makes the behaviour log and then defer to it, so the test needs
        // no relational provider.
        var database = new Mock<DatabaseFacade>(dbContext);
        database.Setup(d => d.CurrentTransaction).Returns(Mock.Of<IDbContextTransaction>());
        var dbFacadeResolver = new Mock<IDbFacadeResolver>();
        dbFacadeResolver.Setup(r => r.Database).Returns(database.Object);

        var logger = new RecordingLogger<TxBehavior<CreateOrder.Command, ResultModel<Guid>>>();
        var behavior = new TxBehavior<CreateOrder.Command, ResultModel<Guid>>(
            dbFacadeResolver.Object, logger);

        var command = new CreateOrder.Command
        {
            CorrelationId = Guid.NewGuid(),
            Event = new CartCheckedOutEvent
            {
                UserId = "user-1",
                CouponCode = "",
                FirstName = "First",
                LastName = "Last",
                Email = Email,
                PaymentToken = PaymentToken,
                CardLast4 = "1111"
            }
        };

        // Act
        await behavior.HandleAsync(command, () => Task.FromResult(ResultModel<Guid>.Create(Guid.NewGuid())), CancellationToken.None);

        // Assert
        logger.Entries.ShouldContain(e => e.Contains(typeof(CreateOrder.Command).FullName!));
        logger.Entries.ShouldAllBe(e => !e.Contains(PaymentToken) && !e.Contains(Email));
    }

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
        var behavior = new TxBehavior<CreateTestCommand, ResultModel<bool>>(
            context, NullLogger<TxBehavior<CreateTestCommand, ResultModel<bool>>>.Instance);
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

    /// <summary>Keeps each entry as an exporter would see it: message plus every structured value.</summary>
    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<string> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var values = state is IEnumerable<KeyValuePair<string, object?>> pairs
                ? pairs.Select(p => $"{p.Key}={Convert.ToString(p.Value)}")
                : [];

            Entries.Add(string.Join(" | ", [formatter(state, exception), .. values]));
        }
    }
}
