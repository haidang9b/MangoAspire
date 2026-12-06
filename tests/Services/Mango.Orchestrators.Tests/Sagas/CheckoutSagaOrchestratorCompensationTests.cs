using EventBus.Events;
using Mango.Infrastructure.Outbox;
using Microsoft.Extensions.Logging;
using System.Text.Json;

namespace Mango.Orchestrators.Tests.Sagas;

/// <summary>
/// REL-SAGA-002: completion confirmed by Orders, <see cref="CheckoutFailedEvent"/> on every failure,
/// the timeout (<see cref="CheckoutSagaOrchestrator.TimeOutAsync"/>) and late replies to a timed-out
/// saga. Mocks show call order; EF InMemory with the real repository and outbox shows what commits.
/// </summary>
public class CheckoutSagaOrchestratorCompensationTests
{
    private const string PaymentToken = "tok_test_0002";
    private const string CouponCode = "SAVE10";

    private static readonly DateTime StuckSince = new(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc);

    private readonly Mock<IOutbox> _outboxMock = new();
    private readonly Mock<ISagaRepository> _sagaRepositoryMock = new();
    private readonly Mock<ILogger<CheckoutSagaOrchestrator>> _loggerMock = new();
    private readonly List<OrderStatus> _savedStatuses = [];
    private readonly List<string> _calls = [];
    private readonly CheckoutSagaOrchestrator _orchestrator;

    public CheckoutSagaOrchestratorCompensationTests()
    {
        _sagaRepositoryMock
            .Setup(r => r.SaveAsync(It.IsAny<CheckoutSagaState>(), It.IsAny<CancellationToken>()))
            .Callback<CheckoutSagaState, CancellationToken>((saga, _) =>
            {
                _savedStatuses.Add(saga.StatusId);
                _calls.Add("save");
            })
            .Returns(Task.CompletedTask);

        _outboxMock
            .Setup(o => o.EnqueueAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()))
            .Callback<IntegrationEvent, CancellationToken>((message, _) => _calls.Add($"enqueue {message.GetType().Name}"))
            .Returns(Task.CompletedTask);

        _orchestrator = new CheckoutSagaOrchestrator(_outboxMock.Object, _sagaRepositoryMock.Object, _loggerMock.Object);
    }

    #region Completion confirmed by Orders

    [Fact]
    public async Task OnPaymentSucceededAsync_When_StockReserved_Then_WaitsForOrdersInCompletingOrder()
    {
        // Arrange
        var saga = CreateSaga(OrderStatus.StockReserved);

        // Act
        await _orchestrator.OnPaymentSucceededAsync(new PaymentSucceededEvent(saga.Id), CancellationToken.None);

        // Assert: not Completed until Orders confirms the order.
        _calls.ShouldBe(["enqueue CompleteOrderCommand", "save"]);
        _savedStatuses.ShouldBe([OrderStatus.CompletingOrder]);
        AssertEnqueuedOnceWithStepId<CompleteOrderCommand>(c => c.Id, saga.Id, SagaCommandId.CompleteOrder);
    }

    [Fact]
    public async Task OnOrderCompletedAsync_When_CompletingOrder_Then_CompletesWithoutEnqueueing()
    {
        // Arrange
        var saga = CreateSaga(OrderStatus.CompletingOrder);

        // Act
        await _orchestrator.OnOrderCompletedAsync(new OrderCompletedEvent(saga.Id, saga.OrderId!.Value), CancellationToken.None);

        // Assert
        _calls.ShouldBe(["save"]);
        _savedStatuses.ShouldBe([OrderStatus.Completed]);
    }

    [Fact]
    public async Task OnOrderCompletedAsync_When_DeliveredTwice_Then_CompletesOnce()
    {
        // Arrange
        var saga = CreateSaga(OrderStatus.CompletingOrder);
        var orderCompleted = new OrderCompletedEvent(saga.Id, saga.OrderId!.Value);

        // Act
        await _orchestrator.OnOrderCompletedAsync(orderCompleted, CancellationToken.None);
        await _orchestrator.OnOrderCompletedAsync(orderCompleted, CancellationToken.None);

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.Completed]);
        _outboxMock.Invocations.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(OrderStatus.StockReserved)]
    [InlineData(OrderStatus.PaymentFailed)]
    [InlineData(OrderStatus.TimedOut)]
    public async Task OnOrderCompletedAsync_When_EventIsOutOfOrder_Then_DoesNothing(OrderStatus status)
    {
        // Arrange
        var saga = CreateSaga(status);

        // Act
        await _orchestrator.OnOrderCompletedAsync(new OrderCompletedEvent(saga.Id, saga.OrderId!.Value), CancellationToken.None);

        // Assert
        AssertNoSideEffects(saga, status);
    }

    [Fact]
    public async Task OnOrderCompletedAsync_When_PaymentSucceededThenOrderCompleted_Then_CommitsCompletedWithOneCompleteOrder()
    {
        // Arrange - real repository and outbox over EF InMemory, one scope per delivery.
        var databaseName = Guid.NewGuid().ToString();
        var (sagaId, orderId) = await SeedSagaAsync(databaseName, OrderStatus.StockReserved);

        // Act
        await using (var first = CreateInMemoryDbContext(databaseName))
        {
            await CreateOrchestrator(first).OnPaymentSucceededAsync(new PaymentSucceededEvent(sagaId), CancellationToken.None);
        }

        OrderStatus afterPayment;
        await using (var check = CreateInMemoryDbContext(databaseName))
        {
            afterPayment = (await check.CheckoutSagaStates.SingleAsync()).StatusId;
        }

        await using (var second = CreateInMemoryDbContext(databaseName))
        {
            await CreateOrchestrator(second).OnOrderCompletedAsync(new OrderCompletedEvent(sagaId, orderId), CancellationToken.None);
        }

        // Assert
        afterPayment.ShouldBe(OrderStatus.CompletingOrder);
        await using var dbContext = CreateInMemoryDbContext(databaseName);
        (await dbContext.CheckoutSagaStates.SingleAsync()).StatusId.ShouldBe(OrderStatus.Completed);
        (await OutboxMessagesAsync<CompleteOrderCommand>(dbContext)).ShouldHaveSingleItem()
            .Id.ShouldBe(SagaCommandId.For(sagaId, SagaCommandId.CompleteOrder));
    }

    #endregion

    #region CheckoutFailedEvent on every failure

    [Fact]
    public async Task OnStockFailedAsync_When_StockReservationFails_Then_EnqueuesCheckoutFailedEventWithTheCart()
    {
        // Arrange
        var saga = CreateSaga(OrderStatus.OrderCreated);

        // Act
        await _orchestrator.OnStockFailedAsync(new StockReservationFailedEvent(saga.Id, saga.OrderId!.Value, "Out of stock"), CancellationToken.None);

        // Assert
        var failed = Enqueued<CheckoutFailedEvent>().ShouldHaveSingleItem();
        AssertCheckoutFailed(failed, saga, "Out of stock");
        _calls.ShouldBe(["enqueue CancelOrderCommand", "enqueue CheckoutFailedEvent", "save"]);
    }

    [Fact]
    public async Task OnPaymentFailedAsync_When_PaymentFails_Then_EnqueuesCheckoutFailedEventWithTheReason()
    {
        // Arrange
        var saga = CreateSaga(OrderStatus.StockReserved);

        // Act
        await _orchestrator.OnPaymentFailedAsync(new PaymentFailedEvent(saga.Id, "Card declined"), CancellationToken.None);

        // Assert
        AssertCheckoutFailed(Enqueued<CheckoutFailedEvent>().ShouldHaveSingleItem(), saga, "Card declined");
        _savedStatuses.ShouldBe([OrderStatus.PaymentFailed]);
    }

    [Fact]
    public async Task OnStockReservedAsync_When_SagaHasNoPaymentToken_Then_EnqueuesCheckoutFailedEvent()
    {
        // Arrange - a saga from before SEC-PCI-001 fails through the payment compensation.
        var saga = CreateSaga(OrderStatus.OrderCreated, paymentToken: null);

        // Act
        await _orchestrator.OnStockReservedAsync(new StockReservedEvent(saga.Id, saga.OrderId!.Value), CancellationToken.None);

        // Assert
        AssertCheckoutFailed(Enqueued<CheckoutFailedEvent>().ShouldHaveSingleItem(), saga,
            CheckoutSagaOrchestrator.MissingPaymentTokenReason);
        _savedStatuses.ShouldBe([OrderStatus.PaymentFailed]);
    }

    [Fact]
    public async Task OnPaymentFailedAsync_When_DeliveredTwice_Then_CommitsOneCheckoutFailedEvent()
    {
        // Arrange
        var databaseName = Guid.NewGuid().ToString();
        var (sagaId, _) = await SeedSagaAsync(databaseName, OrderStatus.StockReserved);
        var paymentFailed = new PaymentFailedEvent(sagaId, "Card declined");

        // Act
        await using (var first = CreateInMemoryDbContext(databaseName))
        {
            await CreateOrchestrator(first).OnPaymentFailedAsync(paymentFailed, CancellationToken.None);
        }

        await using (var second = CreateInMemoryDbContext(databaseName))
        {
            await CreateOrchestrator(second).OnPaymentFailedAsync(paymentFailed, CancellationToken.None);
        }

        // Assert
        await using var dbContext = CreateInMemoryDbContext(databaseName);
        var failed = (await OutboxMessagesAsync<CheckoutFailedEvent>(dbContext)).ShouldHaveSingleItem();
        failed.Id.ShouldBe(SagaCommandId.For(sagaId, SagaCommandId.CheckoutFailed));
        failed.Items.ShouldHaveSingleItem().Count.ShouldBe(2);
    }

    #endregion

    #region Timeout

    [Fact]
    public async Task TimeOutAsync_When_StuckInStarted_Then_TimesOutAndOnlyGivesTheCartBack()
    {
        // Arrange - no order yet, nothing reserved.
        var saga = CreateSaga(OrderStatus.Started, withOrder: false);

        // Act
        var compensated = await _orchestrator.TimeOutAsync(saga.Id, StuckSince, CancellationToken.None);

        // Assert
        compensated.ShouldBeTrue();
        _calls.ShouldBe(["enqueue CheckoutFailedEvent", "save"]);
        _savedStatuses.ShouldBe([OrderStatus.TimedOut]);
        AssertCheckoutFailed(Enqueued<CheckoutFailedEvent>().Single(), saga, "Checkout timed out waiting in Started");
    }

    [Fact]
    public async Task TimeOutAsync_When_StuckInOrderCreated_Then_CancelsTheOrderWithoutReleasingStock()
    {
        // Arrange - the reservation may never have happened, so releasing would invent stock.
        var saga = CreateSaga(OrderStatus.OrderCreated);

        // Act
        var compensated = await _orchestrator.TimeOutAsync(saga.Id, StuckSince, CancellationToken.None);

        // Assert
        compensated.ShouldBeTrue();
        _calls.ShouldBe(["enqueue CancelOrderCommand", "enqueue CheckoutFailedEvent", "save"]);
        _savedStatuses.ShouldBe([OrderStatus.TimedOut]);
        AssertEnqueuedOnceWithStepId<CancelOrderCommand>(c => c.Id, saga.Id, SagaCommandId.CancelOrder);
        Enqueued<CancelOrderCommand>().Single().OrderId.ShouldBe(saga.OrderId!.Value);
        Enqueued<ReleaseProductStockCommand>().ShouldBeEmpty();
    }

    [Fact]
    public async Task TimeOutAsync_When_StuckInStockReserved_Then_ReleasesStockCancelsOrderAndGivesTheCartBack()
    {
        // Arrange - e.g. the zero-total coupon case: CreatePaymentCommand was dead-lettered.
        var saga = CreateSaga(OrderStatus.StockReserved);

        // Act
        var compensated = await _orchestrator.TimeOutAsync(saga.Id, StuckSince, CancellationToken.None);

        // Assert
        compensated.ShouldBeTrue();
        _calls.ShouldBe(["enqueue ReleaseProductStockCommand", "enqueue CancelOrderCommand", "enqueue CheckoutFailedEvent", "save"]);
        _savedStatuses.ShouldBe([OrderStatus.TimedOut]);
        AssertEnqueuedOnceWithStepId<ReleaseProductStockCommand>(c => c.Id, saga.Id, SagaCommandId.ReleaseStock);
        AssertEnqueuedOnceWithStepId<CancelOrderCommand>(c => c.Id, saga.Id, SagaCommandId.CancelOrder);
        AssertEnqueuedOnceWithStepId<CheckoutFailedEvent>(e => e.Id, saga.Id, SagaCommandId.CheckoutFailed);
        Enqueued<ReleaseProductStockCommand>().Single().Items.ShouldHaveSingleItem().Quantity.ShouldBe(2);
    }

    [Fact]
    public async Task TimeOutAsync_When_StuckInCompletingOrder_Then_ReportsItWithoutCompensating()
    {
        // Arrange - the payment was taken: cancelling the order would need a refund.
        var saga = CreateSaga(OrderStatus.CompletingOrder);

        // Act
        var compensated = await _orchestrator.TimeOutAsync(saga.Id, StuckSince, CancellationToken.None);

        // Assert: saved unchanged (the real repository refreshes UpdatedDate) and reported at Error.
        compensated.ShouldBeFalse();
        _savedStatuses.ShouldBe([OrderStatus.CompletingOrder]);
        _outboxMock.Invocations.ShouldBeEmpty();
        VerifyLogged(LogLevel.Error, saga.Id.ToString(), Times.Once());
        VerifyLogged(LogLevel.Error, saga.OrderId!.Value.ToString(), Times.Once());
    }

    [Fact]
    public async Task TimeOutAsync_When_StuckInCompletingOrder_Then_RefreshesUpdatedDateSoTheNextReportIsATimeoutLater()
    {
        // Arrange - SagaRepository stamps UpdatedDate with the system clock, so the cut-off is real time.
        var stuckSince = DateTime.UtcNow.AddMinutes(-15);
        var databaseName = Guid.NewGuid().ToString();
        var (sagaId, _) = await SeedSagaAsync(databaseName, OrderStatus.CompletingOrder, updatedDate: stuckSince.AddHours(-1));

        // Act
        bool firstSweep;
        await using (var first = CreateInMemoryDbContext(databaseName))
        {
            firstSweep = await CreateOrchestrator(first).TimeOutAsync(sagaId, stuckSince, CancellationToken.None);
        }

        // Another instance's sweep with the same cut-off finds the refreshed date and skips it.
        var loggerMock = new Mock<ILogger<CheckoutSagaOrchestrator>>();
        bool sameSweepAgain;
        await using (var second = CreateInMemoryDbContext(databaseName))
        {
            sameSweepAgain = await new CheckoutSagaOrchestrator(new DbContextOutbox(second), new SagaRepository(second), loggerMock.Object)
                .TimeOutAsync(sagaId, stuckSince, CancellationToken.None);
        }

        // Assert
        firstSweep.ShouldBeFalse();
        sameSweepAgain.ShouldBeFalse();
        loggerMock.Verify(logger => logger.Log(LogLevel.Error, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
            It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Never);
        await using var dbContext = CreateInMemoryDbContext(databaseName);
        var saga = await dbContext.CheckoutSagaStates.SingleAsync();
        saga.StatusId.ShouldBe(OrderStatus.CompletingOrder);
        saga.UpdatedDate.ShouldBeGreaterThan(stuckSince);
        (await dbContext.Set<OutboxMessage>().CountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task TimeOutAsync_When_UpdatedAfterTheCutOff_Then_SkipsWithoutSaving()
    {
        // Arrange - a reply moved it on (or it was just reported) after the sweep read it.
        var saga = CreateSaga(OrderStatus.StockReserved, updatedDate: StuckSince.AddSeconds(5));

        // Act
        var compensated = await _orchestrator.TimeOutAsync(saga.Id, StuckSince, CancellationToken.None);

        // Assert
        compensated.ShouldBeFalse();
        AssertNoSideEffects(saga, OrderStatus.StockReserved);
    }

    [Theory]
    [InlineData(OrderStatus.Completed)]
    [InlineData(OrderStatus.StockReservedFailed)]
    [InlineData(OrderStatus.PaymentFailed)]
    [InlineData(OrderStatus.Failed)]
    [InlineData(OrderStatus.TimedOut)]
    public async Task TimeOutAsync_When_SagaIsFinal_Then_SkipsWithoutSaving(OrderStatus status)
    {
        // Arrange
        var saga = CreateSaga(status);

        // Act
        var compensated = await _orchestrator.TimeOutAsync(saga.Id, StuckSince, CancellationToken.None);

        // Assert
        compensated.ShouldBeFalse();
        AssertNoSideEffects(saga, status);
    }

    [Fact]
    public async Task TimeOutAsync_When_AnotherInstanceTimesItOutFirst_Then_RechecksAndDoesNothing()
    {
        // Arrange: two orchestrator instances sweep at once; the other one's save wins.
        var stale = CreateSaga(OrderStatus.StockReserved);
        var current = CopyOf(stale, OrderStatus.TimedOut);
        _sagaRepositoryMock.SetupSequence(r => r.GetAsync(stale.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(stale)
            .ReturnsAsync(current);
        _sagaRepositoryMock.Setup(r => r.SaveAsync(stale, It.IsAny<CancellationToken>())).ThrowsAsync(new DbUpdateConcurrencyException());

        // Act
        var compensated = await _orchestrator.TimeOutAsync(stale.Id, StuckSince, CancellationToken.None);

        // Assert: only the losing attempt enqueued; the real repository discards that with its failed
        // save (SagaRepositoryTests), and nothing follows.
        compensated.ShouldBeFalse();
        _sagaRepositoryMock.Verify(r => r.GetAsync(stale.Id, It.IsAny<CancellationToken>()), Times.Exactly(2));
        _savedStatuses.ShouldBeEmpty();
        _calls.ShouldBe(["enqueue ReleaseProductStockCommand", "enqueue CancelOrderCommand", "enqueue CheckoutFailedEvent"]);
    }

    [Fact]
    public async Task TimeOutAsync_When_ReplyWinsTheRace_Then_RechecksAndLeavesTheSagaToTheReply()
    {
        // Arrange: PaymentSucceededEvent commits between the sweep's read and its save.
        var stale = CreateSaga(OrderStatus.StockReserved);
        var current = CopyOf(stale, OrderStatus.CompletingOrder, updatedDate: StuckSince.AddMinutes(20));
        _sagaRepositoryMock.SetupSequence(r => r.GetAsync(stale.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(stale)
            .ReturnsAsync(current);
        _sagaRepositoryMock.Setup(r => r.SaveAsync(stale, It.IsAny<CancellationToken>())).ThrowsAsync(new DbUpdateConcurrencyException());

        // Act
        var compensated = await _orchestrator.TimeOutAsync(stale.Id, StuckSince, CancellationToken.None);

        // Assert
        compensated.ShouldBeFalse();
        _savedStatuses.ShouldBeEmpty();
        current.StatusId.ShouldBe(OrderStatus.CompletingOrder);
    }

    [Fact]
    public async Task TimeOutAsync_When_TwoSweepsTimeOutTheSameSaga_Then_CommitsTheCompensationOnce()
    {
        // Arrange - real repository and outbox, one scope per sweep (as SagaTimeoutSweeper does).
        var databaseName = Guid.NewGuid().ToString();
        var (sagaId, _) = await SeedSagaAsync(databaseName, OrderStatus.StockReserved, updatedDate: StuckSince.AddHours(-1));

        // Act
        bool first;
        await using (var firstScope = CreateInMemoryDbContext(databaseName))
        {
            first = await CreateOrchestrator(firstScope).TimeOutAsync(sagaId, StuckSince, CancellationToken.None);
        }

        bool second;
        await using (var secondScope = CreateInMemoryDbContext(databaseName))
        {
            second = await CreateOrchestrator(secondScope).TimeOutAsync(sagaId, StuckSince, CancellationToken.None);
        }

        // Assert
        first.ShouldBeTrue();
        second.ShouldBeFalse();
        await using var dbContext = CreateInMemoryDbContext(databaseName);
        (await dbContext.CheckoutSagaStates.SingleAsync()).StatusId.ShouldBe(OrderStatus.TimedOut);
        (await OutboxMessagesAsync<ReleaseProductStockCommand>(dbContext)).ShouldHaveSingleItem()
            .Id.ShouldBe(SagaCommandId.For(sagaId, SagaCommandId.ReleaseStock));
        (await OutboxMessagesAsync<CancelOrderCommand>(dbContext)).ShouldHaveSingleItem()
            .Id.ShouldBe(SagaCommandId.For(sagaId, SagaCommandId.CancelOrder));
        (await OutboxMessagesAsync<CheckoutFailedEvent>(dbContext)).ShouldHaveSingleItem()
            .Id.ShouldBe(SagaCommandId.For(sagaId, SagaCommandId.CheckoutFailed));
    }

    [Theory]
    [InlineData(OrderStatus.Started, SagaCommandId.CreateOrder)]
    [InlineData(OrderStatus.OrderCreated, SagaCommandId.ReserveStock)]
    [InlineData(OrderStatus.StockReserved, SagaCommandId.CreatePayment)]
    public async Task TimeOutAsync_When_AwaitedCommandNeverLeftTheOutbox_Then_DeletesItWithTheCompensation(OrderStatus status, string step)
    {
        // Arrange (OQ-8): e.g. a broker outage left the command Pending; the relay publishes oldest
        // first, so it would go out before the compensation (a charge on a compensated saga).
        var databaseName = Guid.NewGuid().ToString();
        var (sagaId, _) = await SeedSagaAsync(databaseName, status, withOrder: status != OrderStatus.Started, updatedDate: StuckSince.AddHours(-1));
        var commandId = await SeedCommandAsync(databaseName, sagaId, step);

        // Act
        bool compensated;
        await using (var scope = CreateInMemoryDbContext(databaseName))
        {
            compensated = await CreateOrchestrator(scope).TimeOutAsync(sagaId, StuckSince, CancellationToken.None);
        }

        // Assert
        compensated.ShouldBeTrue();
        await using var dbContext = CreateInMemoryDbContext(databaseName);
        (await dbContext.CheckoutSagaStates.SingleAsync()).StatusId.ShouldBe(OrderStatus.TimedOut);
        (await dbContext.Set<OutboxMessage>().AnyAsync(m => m.Id == commandId)).ShouldBeFalse();
        (await OutboxMessagesAsync<CheckoutFailedEvent>(dbContext)).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task TimeOutAsync_When_AwaitedCommandEndedFailed_Then_DeletesItSoAnOperatorRetryCannotSendIt()
    {
        // Arrange
        var databaseName = Guid.NewGuid().ToString();
        var (sagaId, _) = await SeedSagaAsync(databaseName, OrderStatus.StockReserved, updatedDate: StuckSince.AddHours(-1));
        var commandId = await SeedCommandAsync(databaseName, sagaId, SagaCommandId.CreatePayment, OutboxMessageState.Failed,
            attempts: 20, lastError: "Broker unreachable");

        // Act
        await using (var scope = CreateInMemoryDbContext(databaseName))
        {
            await CreateOrchestrator(scope).TimeOutAsync(sagaId, StuckSince, CancellationToken.None);
        }

        // Assert
        await using var dbContext = CreateInMemoryDbContext(databaseName);
        (await dbContext.Set<OutboxMessage>().AnyAsync(m => m.Id == commandId)).ShouldBeFalse();
        (await OutboxMessagesAsync<ReleaseProductStockCommand>(dbContext)).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task TimeOutAsync_When_AwaitedCommandIsBeingPublished_Then_LeavesTheSagaForTheNextSweep()
    {
        // Arrange - a relay has claimed the row and is publishing it right now.
        var databaseName = Guid.NewGuid().ToString();
        var (sagaId, _) = await SeedSagaAsync(databaseName, OrderStatus.StockReserved, updatedDate: StuckSince.AddHours(-1));
        var commandId = await SeedCommandAsync(databaseName, sagaId, SagaCommandId.CreatePayment, OutboxMessageState.InProgress);

        // Act
        bool compensated;
        await using (var scope = CreateInMemoryDbContext(databaseName))
        {
            compensated = await CreateOrchestrator(scope).TimeOutAsync(sagaId, StuckSince, CancellationToken.None);
        }

        // Assert
        compensated.ShouldBeFalse();
        await using var dbContext = CreateInMemoryDbContext(databaseName);
        (await dbContext.CheckoutSagaStates.SingleAsync()).StatusId.ShouldBe(OrderStatus.StockReserved);
        (await dbContext.Set<OutboxMessage>().AsNoTracking().SingleAsync()).Id.ShouldBe(commandId);
    }

    [Fact]
    public async Task TimeOutAsync_When_RelayClaimsTheCommandBeforeTheSave_Then_RechecksAndLeavesTheSaga()
    {
        // Arrange: the discard loses to the relay's claim (the row's concurrency stamp changed), so the
        // save fails and rolls back; the re-check finds the command being published.
        var saga = CreateSaga(OrderStatus.StockReserved);
        _sagaRepositoryMock.SetupSequence(r => r.DiscardUnsentCommandAsync(SagaCommandId.For(saga.Id, SagaCommandId.CreatePayment), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UnsentCommandResult(UnsentCommand.Discarded))
            .ReturnsAsync(new UnsentCommandResult(UnsentCommand.BeingPublished));
        _sagaRepositoryMock.SetupSequence(r => r.GetAsync(saga.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(saga)
            .ReturnsAsync(CopyOf(saga, OrderStatus.StockReserved));
        _sagaRepositoryMock.Setup(r => r.SaveAsync(saga, It.IsAny<CancellationToken>())).ThrowsAsync(new DbUpdateConcurrencyException());

        // Act
        var compensated = await _orchestrator.TimeOutAsync(saga.Id, StuckSince, CancellationToken.None);

        // Assert
        compensated.ShouldBeFalse();
        _savedStatuses.ShouldBeEmpty();
        _sagaRepositoryMock.Verify(r => r.SaveAsync(It.IsAny<CheckoutSagaState>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task TimeOutAsync_When_StockReservedAndThePaymentCommandWentOut_Then_LogsPaymentOutcomeUnknownAtError()
    {
        // Arrange (review W1): Payments may have charged and lost its reply.
        var saga = CreateSaga(OrderStatus.StockReserved);

        // Act
        await _orchestrator.TimeOutAsync(saga.Id, StuckSince, CancellationToken.None);

        // Assert
        VerifyLogged(LogLevel.Error, "payment outcome unknown", Times.Once());
        VerifyLogged(LogLevel.Error, $"correlation id {saga.Id}", Times.Once());
    }

    [Fact]
    public async Task TimeOutAsync_When_PaymentCommandWasNeverSent_Then_LogsAWarningNotAnError()
    {
        // Arrange - Pending and never attempted, then discarded: no charge can have happened.
        var saga = CreateSaga(OrderStatus.StockReserved);
        _sagaRepositoryMock.Setup(r => r.DiscardUnsentCommandAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UnsentCommandResult(UnsentCommand.Discarded));

        // Act
        await _orchestrator.TimeOutAsync(saga.Id, StuckSince, CancellationToken.None);

        // Assert
        VerifyLogged(LogLevel.Error, saga.Id.ToString(), Times.Never());
        VerifyLogged(LogLevel.Warning, "unsent, discarded", Times.Once());
    }

    [Fact]
    public async Task TimeOutAsync_When_PaymentCommandWasAttemptedThenDiscarded_Then_LogsTheAttemptsAndPaymentOutcomeUnknown()
    {
        // Arrange (review I2): e.g. the broker took the message but the confirm was lost, so the row
        // went back to Pending; deleting it stops further publishes, not the one that got through.
        var saga = CreateSaga(OrderStatus.StockReserved);
        _sagaRepositoryMock.Setup(r => r.DiscardUnsentCommandAsync(SagaCommandId.For(saga.Id, SagaCommandId.CreatePayment), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UnsentCommandResult(UnsentCommand.DiscardedAfterAttempts, 3, "The broker did not confirm CreatePaymentCommand"));

        // Act
        var compensated = await _orchestrator.TimeOutAsync(saga.Id, StuckSince, CancellationToken.None);

        // Assert
        compensated.ShouldBeTrue();
        _savedStatuses.ShouldBe([OrderStatus.TimedOut]);
        VerifyLogged(LogLevel.Warning, "after 3 publish attempt(s)", Times.Once());
        VerifyLogged(LogLevel.Warning, "The broker did not confirm CreatePaymentCommand", Times.Once());
        VerifyLogged(LogLevel.Error, "payment outcome unknown", Times.Once());
    }

    [Fact]
    public async Task TimeOutAsync_When_AwaitedCommandWasAttemptedButIsStillPending_Then_DeletesItWithTheCompensation()
    {
        // Arrange - Pending with attempts: a failed publish (e.g. a lost confirm) put it back.
        var databaseName = Guid.NewGuid().ToString();
        var (sagaId, _) = await SeedSagaAsync(databaseName, OrderStatus.StockReserved, updatedDate: StuckSince.AddHours(-1));
        var commandId = await SeedCommandAsync(databaseName, sagaId, SagaCommandId.CreatePayment, attempts: 2, lastError: "Timed out waiting for the confirm");

        // Act
        bool compensated;
        await using (var scope = CreateInMemoryDbContext(databaseName))
        {
            compensated = await CreateOrchestrator(scope).TimeOutAsync(sagaId, StuckSince, CancellationToken.None);
        }

        // Assert
        compensated.ShouldBeTrue();
        await using var dbContext = CreateInMemoryDbContext(databaseName);
        (await dbContext.Set<OutboxMessage>().AnyAsync(m => m.Id == commandId)).ShouldBeFalse();
        (await dbContext.CheckoutSagaStates.SingleAsync()).StatusId.ShouldBe(OrderStatus.TimedOut);
    }

    #endregion

    #region Late replies to a timed-out saga

    [Fact]
    public async Task OnOrderCreatedAsync_When_SagaTimedOutBeforeTheOrder_Then_RecordsAndCancelsTheLateOrder()
    {
        // Arrange - timed out in Started; Orders created the order afterwards (e.g. it was down).
        var saga = CreateSaga(OrderStatus.TimedOut, withOrder: false);
        var lateOrderId = Guid.NewGuid();

        // Act
        await _orchestrator.OnOrderCreatedAsync(new OrderCreatedEvent(saga.Id, lateOrderId), CancellationToken.None);

        // Assert
        _calls.ShouldBe(["enqueue CancelOrderCommand", "save"]);
        _savedStatuses.ShouldBe([OrderStatus.TimedOut]);
        saga.OrderId.ShouldBe(lateOrderId);
        var cancel = Enqueued<CancelOrderCommand>().ShouldHaveSingleItem();
        cancel.OrderId.ShouldBe(lateOrderId);
        cancel.Id.ShouldBe(SagaCommandId.For(saga.Id, SagaCommandId.CancelOrder));
        cancel.Reason.ShouldBe(CheckoutSagaOrchestrator.LateOrderReason);
        Enqueued<ReserveProductStockCommand>().ShouldBeEmpty();
    }

    [Fact]
    public async Task OnOrderCreatedAsync_When_TimedOutSagaAlreadyHasItsOrder_Then_DoesNothing()
    {
        // Arrange - timed out in OrderCreated: the timeout cancelled this order already.
        var saga = CreateSaga(OrderStatus.TimedOut);

        // Act
        await _orchestrator.OnOrderCreatedAsync(new OrderCreatedEvent(saga.Id, saga.OrderId!.Value), CancellationToken.None);

        // Assert
        AssertNoSideEffects(saga, OrderStatus.TimedOut);
    }

    [Fact]
    public async Task OnOrderCreatedAsync_When_LateOrderDeliveredTwice_Then_CommitsOneCancelOrder()
    {
        // Arrange
        var databaseName = Guid.NewGuid().ToString();
        var (sagaId, _) = await SeedSagaAsync(databaseName, OrderStatus.TimedOut, withOrder: false);
        var orderCreated = new OrderCreatedEvent(sagaId, Guid.NewGuid());

        // Act
        await using (var first = CreateInMemoryDbContext(databaseName))
        {
            await CreateOrchestrator(first).OnOrderCreatedAsync(orderCreated, CancellationToken.None);
        }

        await using (var second = CreateInMemoryDbContext(databaseName))
        {
            await CreateOrchestrator(second).OnOrderCreatedAsync(orderCreated, CancellationToken.None);
        }

        // Assert
        await using var dbContext = CreateInMemoryDbContext(databaseName);
        var saga = await dbContext.CheckoutSagaStates.SingleAsync();
        saga.StatusId.ShouldBe(OrderStatus.TimedOut);
        saga.OrderId.ShouldBe(orderCreated.OrderId);
        (await OutboxMessagesAsync<CancelOrderCommand>(dbContext)).ShouldHaveSingleItem()
            .OrderId.ShouldBe(orderCreated.OrderId);
    }

    [Fact]
    public async Task OnStockReservedAsync_When_SagaTimedOut_Then_ReleasesTheLateReservation()
    {
        // Arrange - timed out in OrderCreated, then Products reserved after all.
        var saga = CreateSaga(OrderStatus.TimedOut);

        // Act
        await _orchestrator.OnStockReservedAsync(new StockReservedEvent(saga.Id, saga.OrderId!.Value), CancellationToken.None);

        // Assert
        _calls.ShouldBe(["enqueue ReleaseProductStockCommand", "save"]);
        _savedStatuses.ShouldBe([OrderStatus.TimedOut]);
        AssertEnqueuedOnceWithStepId<ReleaseProductStockCommand>(c => c.Id, saga.Id, SagaCommandId.ReleaseStock);
        Enqueued<CreatePaymentCommand>().ShouldBeEmpty();
    }

    [Fact]
    public async Task OnStockReservedAsync_When_ReleaseIsAlreadyInTheOutbox_Then_ChangesNothing()
    {
        // Arrange (review N1): the timeout in StockReserved, or an earlier delivery, enqueued it.
        var saga = CreateSaga(OrderStatus.TimedOut);
        _sagaRepositoryMock.Setup(r => r.FindCommandStateAsync(SagaCommandId.For(saga.Id, SagaCommandId.ReleaseStock), It.IsAny<CancellationToken>()))
            .ReturnsAsync(OutboxMessageState.Published);

        // Act
        await _orchestrator.OnStockReservedAsync(new StockReservedEvent(saga.Id, saga.OrderId!.Value), CancellationToken.None);

        // Assert
        AssertNoSideEffects(saga, OrderStatus.TimedOut);
    }

    [Fact]
    public async Task OnStockReservedAsync_When_LateReservationDeliveredTwice_Then_CommitsOneReleaseAndSavesOnce()
    {
        // Arrange - real repository and outbox: the second delivery finds the release stored.
        var databaseName = Guid.NewGuid().ToString();
        var (sagaId, orderId) = await SeedSagaAsync(databaseName, OrderStatus.TimedOut);
        var stockReserved = new StockReservedEvent(sagaId, orderId);
        await using (var first = CreateInMemoryDbContext(databaseName))
        {
            await CreateOrchestrator(first).OnStockReservedAsync(stockReserved, CancellationToken.None);
        }

        DateTime updatedAfterFirst;
        await using (var check = CreateInMemoryDbContext(databaseName))
        {
            updatedAfterFirst = (await check.CheckoutSagaStates.AsNoTracking().SingleAsync()).UpdatedDate;
        }

        // Act
        await using (var second = CreateInMemoryDbContext(databaseName))
        {
            await CreateOrchestrator(second).OnStockReservedAsync(stockReserved, CancellationToken.None);
        }

        // Assert
        await using var dbContext = CreateInMemoryDbContext(databaseName);
        (await OutboxMessagesAsync<ReleaseProductStockCommand>(dbContext)).ShouldHaveSingleItem();
        (await dbContext.CheckoutSagaStates.AsNoTracking().SingleAsync()).UpdatedDate.ShouldBe(updatedAfterFirst); // not saved again
    }

    [Fact]
    public async Task OnPaymentSucceededAsync_When_SagaTimedOut_Then_ReportsTheRefundAndEnqueuesNothing()
    {
        // Arrange - timed out in StockReserved, then Payments charged after all.
        var saga = CreateSaga(OrderStatus.TimedOut);

        // Act
        await _orchestrator.OnPaymentSucceededAsync(new PaymentSucceededEvent(saga.Id), CancellationToken.None);

        // Assert
        AssertNoSideEffects(saga, OrderStatus.TimedOut);
        VerifyLogged(LogLevel.Error, "refund", Times.Once());
    }

    #endregion

    private List<T> Enqueued<T>() =>
        _outboxMock.Invocations.Select(invocation => invocation.Arguments[0]).OfType<T>().ToList();

    private void AssertEnqueuedOnceWithStepId<T>(Func<T, Guid> idOf, Guid correlationId, string step)
        => Enqueued<T>().Select(idOf).ShouldBe([SagaCommandId.For(correlationId, step)]);

    private void AssertNoSideEffects(CheckoutSagaState saga, OrderStatus status)
    {
        saga.StatusId.ShouldBe(status);
        _sagaRepositoryMock.Verify(r => r.SaveAsync(It.IsAny<CheckoutSagaState>(), It.IsAny<CancellationToken>()), Times.Never);
        _outboxMock.Invocations.ShouldBeEmpty();
    }

    private static void AssertCheckoutFailed(CheckoutFailedEvent failed, CheckoutSagaState saga, string reason)
    {
        var context = JsonSerializer.Deserialize<CartCheckedOutEvent>(saga.ContextData)!;
        var line = context.CartDetails.Single();

        failed.Id.ShouldBe(SagaCommandId.For(saga.Id, SagaCommandId.CheckoutFailed));
        failed.CorrelationId.ShouldBe(saga.Id);
        failed.CartId.ShouldBe(saga.CartId);
        failed.UserId.ShouldBe(saga.UserId);
        failed.CouponCode.ShouldBe(CouponCode);
        failed.Reason.ShouldBe(reason);
        failed.CheckedOutAt.ShouldBe(context.CreationDate);
        var item = failed.Items.ShouldHaveSingleItem();
        item.ProductId.ShouldBe(line.ProductId);
        item.Count.ShouldBe(line.Count);
    }

    private void VerifyLogged(LogLevel level, string fragment, Times times)
        => _loggerMock.Verify(logger => logger.Log(
                level,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((state, _) => state.ToString()!.Contains(fragment)),
                It.IsAny<Exception?>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            times);

    private static CheckoutSagaOrchestrator CreateOrchestrator(SagaDbContext dbContext) =>
        new(new DbContextOutbox(dbContext), new SagaRepository(dbContext), NullLogger<CheckoutSagaOrchestrator>.Instance);

    private static SagaDbContext CreateInMemoryDbContext(string databaseName) =>
        new(new DbContextOptionsBuilder<SagaDbContext>().UseInMemoryDatabase(databaseName).Options);

    private static async Task<List<T>> OutboxMessagesAsync<T>(SagaDbContext dbContext) =>
        (await dbContext.Set<OutboxMessage>().AsNoTracking().ToListAsync())
            .Select(message => message.Deserialize())
            .OfType<T>()
            .ToList();

    private static CartCheckedOutEvent CreateCheckedOutEvent(string? paymentToken = PaymentToken)
    {
        var cartId = Guid.NewGuid();
        return new CartCheckedOutEvent
        {
            CartId = cartId,
            UserId = "user-1",
            CouponCode = CouponCode,
            FirstName = "First",
            LastName = "Last",
            Email = "user@example.com",
            OrderTotal = 42.50m,
            PaymentToken = paymentToken,
            CardLast4 = paymentToken is null ? null : "1111",
            CartDetails = [new CartCheckedOutEvent.CartDetailsDto { CartHeaderId = cartId, ProductId = Guid.NewGuid(), Count = 2 }],
        };
    }

    private static async Task<(Guid SagaId, Guid OrderId)> SeedSagaAsync(
        string databaseName, OrderStatus status, bool withOrder = true, DateTime? updatedDate = null)
    {
        await using var dbContext = CreateInMemoryDbContext(databaseName);
        var checkedOut = CreateCheckedOutEvent();
        var orderId = Guid.NewGuid();
        var saga = new CheckoutSagaState
        {
            Id = Guid.NewGuid(),
            CartId = checkedOut.CartId,
            SourceEventId = checkedOut.Id,
            OrderId = withOrder ? orderId : null,
            UserId = checkedOut.UserId,
            StatusId = status,
            UpdatedDate = updatedDate ?? StuckSince.AddHours(-1),
            ContextData = JsonSerializer.Serialize(checkedOut),
        };
        dbContext.CheckoutSagaStates.Add(saga);
        await dbContext.SaveChangesAsync();
        return (saga.Id, orderId);
    }

    private CheckoutSagaState CreateSaga(
        OrderStatus status, bool withOrder = true, string? paymentToken = PaymentToken, DateTime? updatedDate = null)
    {
        var checkedOut = CreateCheckedOutEvent(paymentToken);
        var saga = new CheckoutSagaState
        {
            Id = Guid.NewGuid(),
            CartId = checkedOut.CartId,
            SourceEventId = checkedOut.Id,
            OrderId = withOrder ? Guid.NewGuid() : null,
            UserId = checkedOut.UserId,
            StatusId = status,
            UpdatedDate = updatedDate ?? StuckSince.AddMinutes(-10),
            ContextData = JsonSerializer.Serialize(checkedOut),
        };

        _sagaRepositoryMock.Setup(r => r.GetAsync(saga.Id, It.IsAny<CancellationToken>())).ReturnsAsync(saga);
        return saga;
    }

    /// <summary>Stores a step command in the outbox, as the saga's step did, in the given state.</summary>
    private static async Task<Guid> SeedCommandAsync(
        string databaseName, Guid sagaId, string step, OutboxMessageState state = OutboxMessageState.Pending,
        int attempts = 0, string? lastError = null)
    {
        await using var dbContext = CreateInMemoryDbContext(databaseName);
        IntegrationEvent command = step switch
        {
            SagaCommandId.CreateOrder => new CreateOrderCommand(sagaId, Guid.NewGuid(), CreateCheckedOutEvent()),
            SagaCommandId.ReserveStock => new ReserveProductStockCommand { CorrelationId = sagaId },
            _ => new CreatePaymentCommand(sagaId, Guid.NewGuid(), 10m, PaymentToken, "1111", "user@example.com"),
        };
        command.Id = SagaCommandId.For(sagaId, step);
        await new DbContextOutbox(dbContext).EnqueueAsync(command);
        await dbContext.SaveChangesAsync();

        if (state != OutboxMessageState.Pending || attempts > 0)
        {
            // The relay's own transitions are internal to the outbox; set the row as it would.
            var row = await dbContext.Set<OutboxMessage>().SingleAsync(m => m.Id == command.Id);
            dbContext.Entry(row).Property(m => m.State).CurrentValue = state;
            dbContext.Entry(row).Property(m => m.Attempts).CurrentValue = attempts;
            dbContext.Entry(row).Property(m => m.LastError).CurrentValue = lastError;
            await dbContext.SaveChangesAsync();
        }

        return command.Id;
    }

    private static CheckoutSagaState CopyOf(CheckoutSagaState saga, OrderStatus status, DateTime? updatedDate = null) => new()
    {
        Id = saga.Id,
        CartId = saga.CartId,
        SourceEventId = saga.SourceEventId,
        OrderId = saga.OrderId,
        UserId = saga.UserId,
        StatusId = status,
        UpdatedDate = updatedDate ?? saga.UpdatedDate,
        ContextData = saga.ContextData,
    };
}
