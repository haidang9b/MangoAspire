using Mango.Infrastructure.ProcessedMessages;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;

namespace Mango.Infrastructure.Tests.Behaviors;

/// <summary>A service database for the pipeline behaviours: products, the outbox and processed messages.</summary>
public sealed class BehaviorTestDbContext(DbContextOptions options) : AppDbContextBase(options)
{
    public DbSet<TestProduct> Products => Set<TestProduct>();

    /// <summary>InMemory, with transactions accepted as no-ops and an execution strategy that retries once.</summary>
    public static DbContextOptions RetryingOptions(string databaseName)
        => new DbContextOptionsBuilder<BehaviorTestDbContext>()
            .UseInMemoryDatabase(databaseName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .ReplaceService<IExecutionStrategyFactory, RetryOnceExecutionStrategyFactory>()
            .Options;

    public static DbContextOptions Options(string databaseName)
        => new DbContextOptionsBuilder<BehaviorTestDbContext>().UseInMemoryDatabase(databaseName).Options;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyOutboxConfiguration();
        modelBuilder.ApplyProcessedMessageConfiguration();
    }
}

public class TestProduct
{
    public Guid Id { get; set; }

    public int Stock { get; set; }
}

/// <summary>Stands for a transient database failure that the execution strategy retries.</summary>
public sealed class TransientTestException : Exception;

/// <summary>Like Npgsql's retrying strategy, cut down to one retry on <see cref="TransientTestException"/>.</summary>
public sealed class RetryOnceExecutionStrategyFactory(ExecutionStrategyDependencies dependencies) : IExecutionStrategyFactory
{
    public IExecutionStrategy Create() => new RetryOnceExecutionStrategy(dependencies.CurrentContext.Context);

    private sealed class RetryOnceExecutionStrategy(DbContext context) : IExecutionStrategy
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
                // Npgsql's strategy waits between attempts with this token; a cancelled one ends the retries.
                cancellationToken.ThrowIfCancellationRequested();
                return await operation(context, state, cancellationToken);
            }
        }
    }
}
