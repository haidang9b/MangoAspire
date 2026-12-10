using Mango.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Mango.Orchestrators.Tests.Repositories;

public class SagaRepositoryTests
{
    private readonly FailNextSaveInterceptor _failNextSave = new();
    private readonly SagaDbContext _dbContext;
    private readonly SagaRepository _repository;

    public SagaRepositoryTests()
    {
        var options = new DbContextOptionsBuilder<SagaDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .AddInterceptors(_failNextSave)
            .Options;
        _dbContext = new SagaDbContext(options);
        _repository = new SagaRepository(_dbContext);
    }

    [Fact]
    public async Task TryStartAsync_When_NoSagaForEventOrCart_Then_InsertsAndReturnsTrue()
    {
        // Arrange
        var saga = NewSaga(cartId: Guid.NewGuid(), sourceEventId: Guid.NewGuid());

        // Act
        var started = await _repository.TryStartAsync(saga, CancellationToken.None);

        // Assert
        started.ShouldBeTrue();
        (await _dbContext.CheckoutSagaStates.AsNoTracking().SingleAsync()).Id.ShouldBe(saga.Id);
    }

    [Fact]
    public async Task TryStartAsync_When_SameEventAlreadyStartedASaga_Then_ReturnsFalse()
    {
        // Arrange: even a finished saga blocks a late redelivery of its event.
        var sourceEventId = Guid.NewGuid();
        await SeedAsync(NewSaga(Guid.NewGuid(), sourceEventId, OrderStatus.Completed));

        // Act
        var started = await _repository.TryStartAsync(NewSaga(Guid.NewGuid(), sourceEventId), CancellationToken.None);

        // Assert
        started.ShouldBeFalse();
        (await _dbContext.CheckoutSagaStates.CountAsync()).ShouldBe(1);
    }

    [Theory]
    [InlineData(OrderStatus.Started)]
    [InlineData(OrderStatus.OrderCreated)]
    [InlineData(OrderStatus.StockReserved)]
    [InlineData(OrderStatus.CompletingOrder)]
    [InlineData(OrderStatus.Completed)]
    public async Task TryStartAsync_When_CartHasRunningOrCompletedSaga_Then_ReturnsFalse(OrderStatus status)
    {
        // Arrange
        var cartId = Guid.NewGuid();
        await SeedAsync(NewSaga(cartId, Guid.NewGuid(), status));

        // Act
        var started = await _repository.TryStartAsync(NewSaga(cartId, Guid.NewGuid()), CancellationToken.None);

        // Assert
        started.ShouldBeFalse();
        (await _dbContext.CheckoutSagaStates.CountAsync()).ShouldBe(1);
    }

    [Theory]
    [InlineData(OrderStatus.StockReservedFailed)]
    [InlineData(OrderStatus.PaymentFailed)]
    [InlineData(OrderStatus.Failed)]
    [InlineData(OrderStatus.TimedOut)]
    public async Task TryStartAsync_When_CartsEarlierSagaFailed_Then_StartsNewSaga(OrderStatus status)
    {
        // Arrange
        var cartId = Guid.NewGuid();
        await SeedAsync(NewSaga(cartId, Guid.NewGuid(), status));

        // Act
        var started = await _repository.TryStartAsync(NewSaga(cartId, Guid.NewGuid()), CancellationToken.None);

        // Assert
        started.ShouldBeTrue();
        (await _dbContext.CheckoutSagaStates.CountAsync()).ShouldBe(2);
    }

    [Fact]
    public async Task FindBySourceEventIdAsync_When_EventStartedASaga_Then_ReturnsThatSaga()
    {
        // Arrange
        var saga = NewSaga(Guid.NewGuid(), Guid.NewGuid());
        await SeedAsync(saga);
        await SeedAsync(NewSaga(Guid.NewGuid(), Guid.NewGuid()));

        // Act
        var found = await _repository.FindBySourceEventIdAsync(saga.SourceEventId!.Value, CancellationToken.None);

        // Assert
        found.ShouldNotBeNull().Id.ShouldBe(saga.Id);
    }

    [Fact]
    public async Task FindBySourceEventIdAsync_When_NoSagaForEvent_Then_ReturnsNull()
    {
        // Arrange
        await SeedAsync(NewSaga(Guid.NewGuid(), Guid.NewGuid()));

        // Act
        var found = await _repository.FindBySourceEventIdAsync(Guid.NewGuid(), CancellationToken.None);

        // Assert
        found.ShouldBeNull();
    }

    [Fact]
    public async Task TryStartAsync_When_Refused_Then_DiscardsCommandsEnqueuedForTheStart()
    {
        // Arrange: the orchestrator enqueues CreateOrderCommand before TryStartAsync.
        var cartId = Guid.NewGuid();
        await SeedAsync(NewSaga(cartId, Guid.NewGuid()));
        var saga = NewSaga(cartId, Guid.NewGuid());
        await new DbContextOutbox(_dbContext).EnqueueAsync(StepCommand(saga.Id));

        // Act
        var started = await _repository.TryStartAsync(saga, CancellationToken.None);

        // Assert: a later save on the same context writes nothing for the refused start.
        started.ShouldBeFalse();
        _dbContext.ChangeTracker.Entries().ShouldBeEmpty();
        await _dbContext.SaveChangesAsync();
        (await _dbContext.Set<OutboxMessage>().CountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task TryStartAsync_When_Started_Then_CommitsEnqueuedCommandWithTheSaga()
    {
        // Arrange
        var saga = NewSaga(Guid.NewGuid(), Guid.NewGuid());
        var command = StepCommand(saga.Id);
        await new DbContextOutbox(_dbContext).EnqueueAsync(command);

        // Act
        var started = await _repository.TryStartAsync(saga, CancellationToken.None);

        // Assert
        started.ShouldBeTrue();
        (await _dbContext.Set<OutboxMessage>().AsNoTracking().SingleAsync()).Id.ShouldBe(command.Id);
    }

    [Fact]
    public async Task SaveAsync_When_ConcurrencyConflict_Then_ClearsTrackerSoNoEnqueuedCommandIsSavedLater()
    {
        // Arrange
        var saga = NewSaga(Guid.NewGuid(), Guid.NewGuid());
        await SeedAsync(saga);
        var loaded = await _repository.GetAsync(saga.Id, CancellationToken.None);
        loaded.StatusId = OrderStatus.Completed;
        await new DbContextOutbox(_dbContext).EnqueueAsync(StepCommand(saga.Id));
        _failNextSave.Exception = new DbUpdateConcurrencyException("xmin changed");

        // Act
        var act = () => _repository.SaveAsync(loaded, CancellationToken.None);

        // Assert
        await act.ShouldThrowAsync<DbUpdateConcurrencyException>();
        _dbContext.ChangeTracker.Entries().ShouldBeEmpty();
        await _dbContext.SaveChangesAsync();
        (await _dbContext.Set<OutboxMessage>().CountAsync()).ShouldBe(0);
        (await _repository.GetAsync(saga.Id, CancellationToken.None)).StatusId.ShouldBe(OrderStatus.Started);
    }

    [Fact]
    public async Task SaveAsync_When_StepCommandIdAlreadyCommitted_Then_ThrowsConcurrencyExceptionAndClearsTracker()
    {
        // Arrange: a concurrent delivery of the same step committed first; this save's outbox row
        // has the same deterministic Id, so Postgres refuses it on the primary key.
        var saga = NewSaga(Guid.NewGuid(), Guid.NewGuid());
        await SeedAsync(saga);
        var loaded = await _repository.GetAsync(saga.Id, CancellationToken.None);
        loaded.StatusId = OrderStatus.Completed;
        await new DbContextOutbox(_dbContext).EnqueueAsync(StepCommand(saga.Id));
        _failNextSave.Exception = UniqueViolation(OutboxPrimaryKey());

        // Act
        var act = () => _repository.SaveAsync(loaded, CancellationToken.None);

        // Assert: reported like a stale xmin, so the orchestrator reloads and finds the replay.
        var exception = await act.ShouldThrowAsync<DbUpdateConcurrencyException>();
        exception.InnerException.ShouldBeOfType<DbUpdateException>();
        _dbContext.ChangeTracker.Entries().ShouldBeEmpty();
        (await _repository.GetAsync(saga.Id, CancellationToken.None)).StatusId.ShouldBe(OrderStatus.Started);
    }

    [Fact]
    public async Task SaveAsync_When_SaveFailsForAnotherReason_Then_RethrowsUnchanged()
    {
        // Arrange
        var saga = NewSaga(Guid.NewGuid(), Guid.NewGuid());
        await SeedAsync(saga);
        var loaded = await _repository.GetAsync(saga.Id, CancellationToken.None);
        loaded.StatusId = OrderStatus.Completed;
        var failure = new DbUpdateException("connection reset");
        _failNextSave.Exception = failure;

        // Act
        var act = () => _repository.SaveAsync(loaded, CancellationToken.None);

        // Assert
        (await act.ShouldThrowAsync<DbUpdateException>()).ShouldBeSameAs(failure);
    }

    [Theory]
    [InlineData("pk_checkout_saga_states")]
    [InlineData("ix_checkout_saga_states_cart_id")]
    [InlineData("ix_some_future_unique_index")]
    [InlineData(null)]
    public async Task SaveAsync_When_OtherUniqueViolation_Then_RethrowsUnchanged(string? constraintName)
    {
        // Arrange: only the outbox primary key means "the same step committed first"; any other
        // unique violation is an integrity error and must not be retried as a lost race.
        var saga = NewSaga(Guid.NewGuid(), Guid.NewGuid());
        await SeedAsync(saga);
        var loaded = await _repository.GetAsync(saga.Id, CancellationToken.None);
        loaded.StatusId = OrderStatus.Completed;
        var failure = UniqueViolation(constraintName);
        _failNextSave.Exception = failure;

        // Act
        var act = () => _repository.SaveAsync(loaded, CancellationToken.None);

        // Assert
        (await act.ShouldThrowAsync<DbUpdateException>()).ShouldBeSameAs(failure);
    }

    [Fact]
    public async Task SaveAsync_When_SagaWasNeverStarted_Then_ThrowsAndInsertsNothing()
    {
        // Arrange: sagas are created only by TryStartAsync.
        var saga = NewSaga(Guid.NewGuid(), Guid.NewGuid());

        // Act
        var act = () => _repository.SaveAsync(saga, CancellationToken.None);

        // Assert
        await act.ShouldThrowAsync<InvalidOperationException>();
        await _dbContext.SaveChangesAsync();
        (await _dbContext.CheckoutSagaStates.CountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task SaveAsync_When_TrackedSagaRowWasDeleted_Then_ThrowsConcurrencyExceptionAndClearsTracker()
    {
        // Arrange - PERF-API-001. The row is deleted behind the tracked saga's back, so a re-read
        // would find nothing ("Saga not found"); going straight to the UPDATE finds no row to change,
        // which is reported like any lost race.
        var (root, databaseName) = (new InMemoryDatabaseRoot(), Guid.NewGuid().ToString());
        var saga = NewSaga(Guid.NewGuid(), Guid.NewGuid());
        await using (var seed = SharedContext(root, databaseName))
        {
            seed.CheckoutSagaStates.Add(saga);
            await seed.SaveChangesAsync();
        }

        await using var dbContext = SharedContext(root, databaseName);
        var repository = new SagaRepository(dbContext);
        var loaded = await repository.GetAsync(saga.Id, CancellationToken.None);
        loaded.StatusId = OrderStatus.OrderCreated;

        await using (var other = SharedContext(root, databaseName))
        {
            other.CheckoutSagaStates.Remove(await other.CheckoutSagaStates.SingleAsync());
            await other.SaveChangesAsync();
        }

        // Act
        var act = () => repository.SaveAsync(loaded, CancellationToken.None);

        // Assert
        await act.ShouldThrowAsync<DbUpdateConcurrencyException>();
        dbContext.ChangeTracker.Entries().ShouldBeEmpty();
    }

    [Fact]
    public async Task SaveAsync_When_GivenAnUntrackedCopy_Then_LoadsTheSagaAndSavesTheTransition()
    {
        // Arrange - not how the orchestrator calls it (it passes GetAsync's instance), but supported.
        var saga = NewSaga(Guid.NewGuid(), Guid.NewGuid());
        await SeedAsync(saga);
        var copy = NewSaga(saga.CartId, saga.SourceEventId!.Value, OrderStatus.OrderCreated);
        copy.Id = saga.Id;
        copy.OrderId = Guid.NewGuid();

        // Act
        await _repository.SaveAsync(copy, CancellationToken.None);

        // Assert
        var stored = await _dbContext.CheckoutSagaStates.AsNoTracking().SingleAsync();
        stored.StatusId.ShouldBe(OrderStatus.OrderCreated);
        stored.OrderId.ShouldBe(copy.OrderId);
    }

    [Theory]
    [InlineData(nameof(CheckoutSagaState.SourceEventId))]
    [InlineData(nameof(CheckoutSagaState.CartId))]
    public async Task TryStartAsync_When_RacingInsertHitsSagaUniqueIndex_Then_ReturnsFalseAndClearsTracker(string indexedProperty)
    {
        // Arrange: another delivery inserted after this one's pre-check, so the insert itself is refused.
        var saga = NewSaga(Guid.NewGuid(), Guid.NewGuid());
        await new DbContextOutbox(_dbContext).EnqueueAsync(StepCommand(saga.Id));
        _failNextSave.Exception = UniqueViolation(SagaUniqueIndex(indexedProperty));

        // Act
        var started = await _repository.TryStartAsync(saga, CancellationToken.None);

        // Assert
        started.ShouldBeFalse();
        _dbContext.ChangeTracker.Entries().ShouldBeEmpty();
        await _dbContext.SaveChangesAsync();
        (await _dbContext.CheckoutSagaStates.CountAsync()).ShouldBe(0);
        (await _dbContext.Set<OutboxMessage>().CountAsync()).ShouldBe(0);
    }

    [Theory]
    [InlineData("outbox primary key")]
    [InlineData("pk_checkout_saga_states")]
    [InlineData("ix_some_future_unique_index")]
    public async Task TryStartAsync_When_OtherUniqueViolation_Then_RethrowsUnchanged(string constraint)
    {
        // Arrange: only the saga's two unique indexes mean "a duplicate checkout won the race".
        var saga = NewSaga(Guid.NewGuid(), Guid.NewGuid());
        var failure = UniqueViolation(constraint == "outbox primary key" ? OutboxPrimaryKey() : constraint);
        _failNextSave.Exception = failure;

        // Act
        var act = () => _repository.TryStartAsync(saga, CancellationToken.None);

        // Assert
        (await act.ShouldThrowAsync<DbUpdateException>()).ShouldBeSameAs(failure);
    }

    [Fact]
    public void ConstraintNames_When_ModelIsBuiltForPostgres_Then_MatchTheNamesPostgresReports()
    {
        // Arrange: configured like the service (Npgsql + snake case); building the model opens no connection.
        using var dbContext = new SagaDbContext(new DbContextOptionsBuilder<SagaDbContext>()
            .UseNpgsql("Host=unused")
            .UseSnakeCaseNamingConvention()
            .Options);

        // Act
        var outboxPrimaryKey = SagaRepository.OutboxPrimaryKeyName(dbContext.Model);
        var sagaUniqueIndexes = SagaRepository.SagaUniqueIndexNames(dbContext.Model);

        // Assert: the constraint names PostgreSQL 16 reported on the scratch database.
        outboxPrimaryKey.ShouldBe("pk_outbox_messages");
        sagaUniqueIndexes.ShouldBe(
            ["ix_checkout_saga_states_cart_id", "ix_checkout_saga_states_source_event_id"],
            ignoreOrder: true);
    }

    [Fact]
    public void CartIndexFilter_When_ModelIsBuiltForPostgres_Then_LeavesOutEveryFailedStatusIncludingTimedOut()
    {
        // Arrange
        using var dbContext = new ProductDbContextFactory().CreateDbContext([]);

        // Act
        var filter = dbContext.Model.FindEntityType(typeof(CheckoutSagaState))!.GetIndexes()
            .Single(index => index.IsUnique && index.Properties.Single().Name == nameof(CheckoutSagaState.CartId))
            .GetFilter();

        // Assert: a timed-out saga, like a failed one, lets its cart check out again.
        filter.ShouldBe("status_id NOT IN (4, 6, 8, 10) AND source_event_id IS NOT NULL");
    }

    [Fact]
    public void HasPendingModelChanges_When_ModelComparedWithLatestMigration_Then_ReturnsFalse()
    {
        // Arrange - the design-time factory the migrations use; no connection is opened.
        using var dbContext = new ProductDbContextFactory().CreateDbContext([]);

        // Act
        var hasPendingChanges = dbContext.Database.HasPendingModelChanges();

        // Assert
        hasPendingChanges.ShouldBeFalse();
    }

    [Fact]
    public async Task FindStuckAsync_When_SagasWaitPastTheCutOff_Then_ReturnsThoseInTimeoutStatusesOldestFirst()
    {
        // Arrange
        var cutOff = new DateTime(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc);
        var stockReserved = await SeedAtAsync(OrderStatus.StockReserved, cutOff.AddMinutes(-20));
        var started = await SeedAtAsync(OrderStatus.Started, cutOff.AddMinutes(-60));
        var orderCreated = await SeedAtAsync(OrderStatus.OrderCreated, cutOff.AddMinutes(-30));
        var completingOrder = await SeedAtAsync(OrderStatus.CompletingOrder, cutOff.AddMinutes(-1));
        await SeedAtAsync(OrderStatus.Started, cutOff.AddMinutes(1));            // still within the timeout
        await SeedAtAsync(OrderStatus.Completed, cutOff.AddMinutes(-90));        // final
        await SeedAtAsync(OrderStatus.PaymentFailed, cutOff.AddMinutes(-90));    // final
        await SeedAtAsync(OrderStatus.TimedOut, cutOff.AddMinutes(-90));         // already timed out

        // Act
        var stuck = await _repository.FindStuckAsync(cutOff, max: 10);

        // Assert
        stuck.ShouldBe([started, orderCreated, stockReserved, completingOrder]);
    }

    [Fact]
    public async Task FindStuckAsync_When_MoreStuckThanTheBatch_Then_ReturnsTheLongestWaiting()
    {
        // Arrange
        var cutOff = new DateTime(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc);
        var oldest = await SeedAtAsync(OrderStatus.Started, cutOff.AddMinutes(-50));
        var older = await SeedAtAsync(OrderStatus.Started, cutOff.AddMinutes(-40));
        await SeedAtAsync(OrderStatus.Started, cutOff.AddMinutes(-30));

        // Act
        var stuck = await _repository.FindStuckAsync(cutOff, max: 2);

        // Assert
        stuck.ShouldBe([oldest, older]);
    }

    [Theory]
    [InlineData(OutboxMessageState.Pending)]
    public async Task DiscardUnsentCommandAsync_When_CommandNeverLeftTheOutbox_Then_TheNextSaveDeletesIt(OutboxMessageState state)
    {
        // Arrange
        var (root, databaseName) = (new InMemoryDatabaseRoot(), Guid.NewGuid().ToString());
        var (sagaId, commandId) = await SeedSagaWithCommandAsync(root, databaseName, state);
        await using var dbContext = SharedContext(root, databaseName);
        var repository = new SagaRepository(dbContext);
        var saga = await repository.GetAsync(sagaId, CancellationToken.None);

        // Act
        var result = await repository.DiscardUnsentCommandAsync(commandId, CancellationToken.None);
        saga.StatusId = OrderStatus.TimedOut;
        await repository.SaveAsync(saga, CancellationToken.None);

        // Assert
        result.Outcome.ShouldBe(UnsentCommand.Discarded);
        await using var check = SharedContext(root, databaseName);
        (await check.Set<OutboxMessage>().AnyAsync(m => m.Id == commandId)).ShouldBeFalse();
        (await check.CheckoutSagaStates.SingleAsync()).StatusId.ShouldBe(OrderStatus.TimedOut);
    }

    [Theory]
    [InlineData(OutboxMessageState.Pending, 2)]   // a failed attempt, e.g. a lost confirm, put it back
    [InlineData(OutboxMessageState.Failed, 20)]   // gave up after MaxAttempts
    public async Task DiscardUnsentCommandAsync_When_CommandWasAttempted_Then_DeletesItButReportsItMayHaveGoneOut(OutboxMessageState state, int attempts)
    {
        // Arrange (review I2)
        var (root, databaseName) = (new InMemoryDatabaseRoot(), Guid.NewGuid().ToString());
        var (sagaId, commandId) = await SeedSagaWithCommandAsync(root, databaseName, state, attempts, "Broker unreachable");
        await using var dbContext = SharedContext(root, databaseName);
        var repository = new SagaRepository(dbContext);
        var saga = await repository.GetAsync(sagaId, CancellationToken.None);

        // Act
        var result = await repository.DiscardUnsentCommandAsync(commandId, CancellationToken.None);
        await repository.SaveAsync(saga, CancellationToken.None);

        // Assert
        result.ShouldBe(new UnsentCommandResult(UnsentCommand.DiscardedAfterAttempts, attempts, "Broker unreachable"));
        await using var check = SharedContext(root, databaseName);
        (await check.Set<OutboxMessage>().AnyAsync(m => m.Id == commandId)).ShouldBeFalse();
    }

    [Fact]
    public async Task DiscardUnsentCommandAsync_When_CommandIsBeingPublished_Then_ReportsItAndKeepsIt()
    {
        // Arrange
        var (root, databaseName) = (new InMemoryDatabaseRoot(), Guid.NewGuid().ToString());
        var (_, commandId) = await SeedSagaWithCommandAsync(root, databaseName, OutboxMessageState.InProgress);
        await using var dbContext = SharedContext(root, databaseName);

        // Act
        var result = await new SagaRepository(dbContext).DiscardUnsentCommandAsync(commandId, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        // Assert
        result.Outcome.ShouldBe(UnsentCommand.BeingPublished);
        await using var check = SharedContext(root, databaseName);
        (await check.Set<OutboxMessage>().AnyAsync(m => m.Id == commandId)).ShouldBeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DiscardUnsentCommandAsync_When_CommandPublishedOrNotStored_Then_ReportsItWentOut(bool stored)
    {
        // Arrange - not stored: pruned after publishing, or a saga from before the outbox.
        var (root, databaseName) = (new InMemoryDatabaseRoot(), Guid.NewGuid().ToString());
        var (_, commandId) = await SeedSagaWithCommandAsync(root, databaseName, OutboxMessageState.Published);
        await using var dbContext = SharedContext(root, databaseName);

        // Act
        var result = await new SagaRepository(dbContext).DiscardUnsentCommandAsync(stored ? commandId : Guid.NewGuid(), CancellationToken.None);

        // Assert
        result.Outcome.ShouldBe(UnsentCommand.AlreadySent);
        dbContext.ChangeTracker.Entries<OutboxMessage>().ShouldAllBe(e => e.State != EntityState.Deleted);
    }

    [Fact]
    public async Task DiscardUnsentCommandAsync_When_RelayClaimsTheRowBeforeTheSave_Then_TheSaveIsALostRaceAndTheRowStays()
    {
        // Arrange - the relay's claim changes the row's concurrency stamp after the discard read it.
        var (root, databaseName) = (new InMemoryDatabaseRoot(), Guid.NewGuid().ToString());
        var (sagaId, commandId) = await SeedSagaWithCommandAsync(root, databaseName, OutboxMessageState.Pending);
        await using var dbContext = SharedContext(root, databaseName);
        var repository = new SagaRepository(dbContext);
        var saga = await repository.GetAsync(sagaId, CancellationToken.None);
        await repository.DiscardUnsentCommandAsync(commandId, CancellationToken.None);
        saga.StatusId = OrderStatus.TimedOut;

        await using (var relay = SharedContext(root, databaseName))
        {
            var row = await relay.Set<OutboxMessage>().SingleAsync(m => m.Id == commandId);
            relay.Entry(row).Property(m => m.State).CurrentValue = OutboxMessageState.InProgress;
            relay.Entry(row).Property(m => m.ConcurrencyStamp).CurrentValue = Guid.NewGuid();
            await relay.SaveChangesAsync();
        }

        // Act
        var act = () => repository.SaveAsync(saga, CancellationToken.None);

        // Assert
        await act.ShouldThrowAsync<DbUpdateConcurrencyException>();
        await using var check = SharedContext(root, databaseName);
        (await check.Set<OutboxMessage>().SingleAsync(m => m.Id == commandId)).State.ShouldBe(OutboxMessageState.InProgress);
        // On PostgreSQL the one SaveChanges is a transaction, so the saga's TimedOut rolls back with the
        // failed delete; EF InMemory has no transactions, so that half is not asserted here.
        dbContext.ChangeTracker.Entries().ShouldBeEmpty(); // cleared for the orchestrator's re-check
    }

    [Fact]
    public async Task FindCommandStateAsync_When_CommandStoredOrNot_Then_ReturnsItsStateOrNull()
    {
        // Arrange
        var (root, databaseName) = (new InMemoryDatabaseRoot(), Guid.NewGuid().ToString());
        var (_, commandId) = await SeedSagaWithCommandAsync(root, databaseName, OutboxMessageState.Pending);
        await using var dbContext = SharedContext(root, databaseName);
        var repository = new SagaRepository(dbContext);

        // Act
        var stored = await repository.FindCommandStateAsync(commandId, CancellationToken.None);
        var missing = await repository.FindCommandStateAsync(Guid.NewGuid(), CancellationToken.None);

        // Assert
        stored.ShouldBe(OutboxMessageState.Pending);
        missing.ShouldBeNull();
    }

    private static SagaDbContext SharedContext(InMemoryDatabaseRoot root, string databaseName)
        => new(new DbContextOptionsBuilder<SagaDbContext>().UseInMemoryDatabase(databaseName, root).Options);

    /// <summary>A saga in StockReserved and its create-payment command, stored in the given outbox state.</summary>
    private static async Task<(Guid SagaId, Guid CommandId)> SeedSagaWithCommandAsync(
        InMemoryDatabaseRoot root, string databaseName, OutboxMessageState state, int attempts = 0, string? lastError = null)
    {
        await using var dbContext = SharedContext(root, databaseName);
        var saga = NewSaga(Guid.NewGuid(), Guid.NewGuid(), OrderStatus.StockReserved);
        dbContext.CheckoutSagaStates.Add(saga);
        var command = new CreatePaymentCommand(saga.Id, Guid.NewGuid(), 10m, "tok_test", "1111", "user@example.com")
        {
            Id = SagaCommandId.For(saga.Id, SagaCommandId.CreatePayment)
        };
        await new DbContextOutbox(dbContext).EnqueueAsync(command);
        await dbContext.SaveChangesAsync();

        if (state != OutboxMessageState.Pending || attempts > 0)
        {
            var row = await dbContext.Set<OutboxMessage>().SingleAsync();
            dbContext.Entry(row).Property(m => m.State).CurrentValue = state;
            dbContext.Entry(row).Property(m => m.Attempts).CurrentValue = attempts;
            dbContext.Entry(row).Property(m => m.LastError).CurrentValue = lastError;
            await dbContext.SaveChangesAsync();
        }

        return (saga.Id, command.Id);
    }

    private async Task<Guid> SeedAtAsync(OrderStatus status, DateTime updatedDate)
    {
        var saga = NewSaga(Guid.NewGuid(), Guid.NewGuid(), status);
        saga.UpdatedDate = updatedDate;
        await SeedAsync(saga);
        return saga.Id;
    }

    private static CompleteOrderCommand StepCommand(Guid sagaId) => new(sagaId, Guid.NewGuid())
    {
        Id = SagaCommandId.For(sagaId, SagaCommandId.CompleteOrder)
    };

    private string? OutboxPrimaryKey()
        => _dbContext.Model.FindEntityType(typeof(OutboxMessage))!.FindPrimaryKey()!.GetName();

    private string? SagaUniqueIndex(string property)
        => _dbContext.Model.FindEntityType(typeof(CheckoutSagaState))!.GetIndexes()
            .Single(index => index.IsUnique && index.Properties.Single().Name == property)
            .GetDatabaseName();

    /// <summary>What EF throws when PostgreSQL refuses a row on <paramref name="constraintName"/>.</summary>
    private static DbUpdateException UniqueViolation(string? constraintName) => new(
        "An error occurred while saving the entity changes.",
        new PostgresException(
            $"duplicate key value violates unique constraint \"{constraintName}\"",
            "ERROR",
            "ERROR",
            PostgresErrorCodes.UniqueViolation,
            constraintName: constraintName));

    private async Task SeedAsync(CheckoutSagaState saga)
    {
        _dbContext.CheckoutSagaStates.Add(saga);
        await _dbContext.SaveChangesAsync();
        _dbContext.ChangeTracker.Clear();
    }

    private static CheckoutSagaState NewSaga(Guid cartId, Guid sourceEventId, OrderStatus status = OrderStatus.Started) => new()
    {
        Id = Guid.NewGuid(),
        CartId = cartId,
        SourceEventId = sourceEventId,
        UserId = "user-1",
        StatusId = status,
        ContextData = "{}",
    };
}
