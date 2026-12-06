using EventBus.Events;
using Mango.Infrastructure.Outbox;
using System.Text.Json;

namespace Mango.Orchestrators.Tests.Sagas;

public class CheckoutSagaOrchestratorTests
{
    private const string PaymentToken = "tok_test_0001";

    private readonly Mock<IOutbox> _outboxMock = new();
    private readonly Mock<ISagaRepository> _sagaRepositoryMock = new();
    private readonly List<OrderStatus> _savedStatuses = [];
    private readonly List<string> _calls = [];
    private readonly CheckoutSagaOrchestrator _orchestrator;

    public CheckoutSagaOrchestratorTests()
    {
        // The orchestrator mutates the saga instance it loaded, so record the status at save time.
        _sagaRepositoryMock
            .Setup(r => r.SaveAsync(It.IsAny<CheckoutSagaState>(), It.IsAny<CancellationToken>()))
            .Callback<CheckoutSagaState, CancellationToken>((saga, _) =>
            {
                _savedStatuses.Add(saga.StatusId);
                _calls.Add("save");
            })
            .Returns(Task.CompletedTask);

        _sagaRepositoryMock
            .Setup(r => r.TryStartAsync(It.IsAny<CheckoutSagaState>(), It.IsAny<CancellationToken>()))
            .Callback<CheckoutSagaState, CancellationToken>((saga, _) =>
            {
                _savedStatuses.Add(saga.StatusId);
                _calls.Add("start");
            })
            .ReturnsAsync(true);

        _outboxMock
            .Setup(o => o.EnqueueAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()))
            .Callback<IntegrationEvent, CancellationToken>((command, _) => _calls.Add($"enqueue {command.GetType().Name}"))
            .Returns(Task.CompletedTask);

        _orchestrator = new CheckoutSagaOrchestrator(
            _outboxMock.Object,
            _sagaRepositoryMock.Object,
            NullLogger<CheckoutSagaOrchestrator>.Instance);
    }

    [Fact]
    public async Task StartAsync_When_CartCheckedOut_Then_EnqueuesCreateOrderBeforeSavingSaga()
    {
        // Arrange - the outbox and the repository share one SagaDbContext, so a command enqueued
        // before TryStartAsync commits in the same SaveChangesAsync as the new saga.
        var checkedOut = CreateCheckedOutEvent(Guid.NewGuid());

        // Act
        await _orchestrator.StartAsync(checkedOut, CancellationToken.None);

        // Assert
        _calls.ShouldBe(["enqueue CreateOrderCommand", "start"]);
        _savedStatuses.ShouldBe([OrderStatus.Started]);
    }

    [Fact]
    public async Task StartAsync_When_GivenTheConsumerToken_Then_PassesItToTheRepositoryAndTheOutbox()
    {
        // Arrange - REFACTOR-CONFIG-001: the consumer's stopping token reaches every async call.
        using var consumerStopping = new CancellationTokenSource();
        var token = consumerStopping.Token;
        var checkedOut = CreateCheckedOutEvent(Guid.NewGuid());

        // Act
        await _orchestrator.StartAsync(checkedOut, token);

        // Assert
        _sagaRepositoryMock.Verify(r => r.FindBySourceEventIdAsync(checkedOut.Id, token), Times.Once);
        _outboxMock.Verify(o => o.EnqueueAsync(It.IsAny<CreateOrderCommand>(), token), Times.Once);
        _sagaRepositoryMock.Verify(r => r.TryStartAsync(It.IsAny<CheckoutSagaState>(), token), Times.Once);
    }

    [Fact]
    public async Task OnPaymentFailedAsync_When_GivenTheConsumerToken_Then_PassesItToEveryRepositoryAndOutboxCall()
    {
        // Arrange - a compensation: one load, three commands, one save.
        using var consumerStopping = new CancellationTokenSource();
        var token = consumerStopping.Token;
        var saga = CreateSaga(OrderStatus.StockReserved);

        // Act
        await _orchestrator.OnPaymentFailedAsync(new PaymentFailedEvent(saga.Id, "Card declined"), token);

        // Assert
        _sagaRepositoryMock.Verify(r => r.GetAsync(saga.Id, token), Times.Once);
        _outboxMock.Verify(o => o.EnqueueAsync(It.IsAny<IntegrationEvent>(), token), Times.Exactly(3));
        _outboxMock.Verify(o => o.EnqueueAsync(It.IsAny<IntegrationEvent>(), It.Is<CancellationToken>(t => t != token)), Times.Never);
        _sagaRepositoryMock.Verify(r => r.SaveAsync(saga, token), Times.Once);
    }

    [Fact]
    public async Task OnOrderCreatedAsync_When_OrderCreated_Then_EnqueuesReserveStockBeforeSavingSaga()
    {
        // Arrange
        var saga = CreateSaga(OrderStatus.Started);

        // Act
        await _orchestrator.OnOrderCreatedAsync(new OrderCreatedEvent(saga.Id, saga.OrderId!.Value), CancellationToken.None);

        // Assert
        _calls.ShouldBe(["enqueue ReserveProductStockCommand", "save"]);
        _savedStatuses.ShouldBe([OrderStatus.OrderCreated]);
    }

    [Fact]
    public async Task OnStockFailedAsync_When_StockReservationFails_Then_SavesStockReservedFailedAndCancelsOrder()
    {
        // Arrange
        var saga = CreateSaga(OrderStatus.OrderCreated);

        // Act
        await _orchestrator.OnStockFailedAsync(new StockReservationFailedEvent(saga.Id, saga.OrderId!.Value, "Out of stock"), CancellationToken.None);

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.StockReservedFailed]);
        _outboxMock.Verify(o => o.EnqueueAsync(It.Is<CancelOrderCommand>(c =>
            c.CorrelationId == saga.Id && c.OrderId == saga.OrderId), It.IsAny<CancellationToken>()), Times.Once);
        _calls.ShouldBe(["enqueue CancelOrderCommand", "enqueue CheckoutFailedEvent", "save"]);
    }

    [Fact]
    public async Task OnPaymentFailedAsync_When_PaymentFails_Then_SavesPaymentFailedAndCompensates()
    {
        // Arrange
        var saga = CreateSaga(OrderStatus.StockReserved);

        // Act
        await _orchestrator.OnPaymentFailedAsync(new PaymentFailedEvent(saga.Id, "Card declined"), CancellationToken.None);

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.PaymentFailed]);
        _outboxMock.Verify(o => o.EnqueueAsync(It.Is<ReleaseProductStockCommand>(c =>
            c.CorrelationId == saga.Id), It.IsAny<CancellationToken>()), Times.Once);
        _outboxMock.Verify(o => o.EnqueueAsync(It.Is<CancelOrderCommand>(c =>
            c.CorrelationId == saga.Id && c.OrderId == saga.OrderId), It.IsAny<CancellationToken>()), Times.Once);
        _calls.ShouldBe(["enqueue ReleaseProductStockCommand", "enqueue CancelOrderCommand", "enqueue CheckoutFailedEvent", "save"]);
    }

    [Fact]
    public async Task StartAsync_When_CartCheckedOut_Then_StoresContextWithTokenAndNoCardData()
    {
        // Arrange
        CheckoutSagaState? saved = null;
        _sagaRepositoryMock
            .Setup(r => r.TryStartAsync(It.IsAny<CheckoutSagaState>(), It.IsAny<CancellationToken>()))
            .Callback<CheckoutSagaState, CancellationToken>((saga, _) => saved = saga)
            .ReturnsAsync(true);

        var checkedOut = new CartCheckedOutEvent
        {
            CartId = Guid.NewGuid(),
            UserId = "user-1",
            CouponCode = "",
            FirstName = "First",
            LastName = "Last",
            Email = "user@example.com",
            PaymentToken = PaymentToken,
            CardLast4 = "1111",
        };

        // Act
        await _orchestrator.StartAsync(checkedOut, CancellationToken.None);

        // Assert
        saved.ShouldNotBeNull();
        saved.ContextData.ShouldContain(PaymentToken);
        saved.ContextData.ShouldNotContain("CardNumber", Case.Insensitive);
        saved.ContextData.ShouldNotContain("CVV", Case.Insensitive);
        saved.ContextData.ShouldNotContain("ExpiryMonthYear", Case.Insensitive);
    }

    [Fact]
    public async Task StartAsync_When_LinesCarryProductNameAndPrice_Then_CreateOrderCommandAndContextKeepThem()
    {
        // Arrange - BUG-ORDER-001: Orders stores each line's product name and unit price from the
        // event the saga nests in CreateOrderCommand, so the saga must not drop them.
        CheckoutSagaState? saved = null;
        _sagaRepositoryMock
            .Setup(r => r.TryStartAsync(It.IsAny<CheckoutSagaState>(), It.IsAny<CancellationToken>()))
            .Callback<CheckoutSagaState, CancellationToken>((saga, _) => saved = saga)
            .ReturnsAsync(true);
        var enqueued = new List<IntegrationEvent>();
        _outboxMock
            .Setup(o => o.EnqueueAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()))
            .Callback<IntegrationEvent, CancellationToken>((command, _) => enqueued.Add(command))
            .Returns(Task.CompletedTask);

        var productId = Guid.NewGuid();
        var checkedOut = CreateCheckedOutEvent(Guid.NewGuid());
        checkedOut.CartDetails =
        [
            new CartCheckedOutEvent.CartDetailsDto { ProductId = productId, Count = 2, ProductName = "Mango Smoothie", Price = 12.50m }
        ];

        // Act
        await _orchestrator.StartAsync(checkedOut, CancellationToken.None);

        // Assert - the outbox stores the command serialised by its runtime type, and the event bus
        // reads it back with its own options.
        var command = enqueued.ShouldHaveSingleItem();
        var delivered = JsonSerializer.Deserialize<CreateOrderCommand>(
            JsonSerializer.Serialize(command, command.GetType()), new EventBusSubscriptionInfo().JsonSerializerOptions);
        delivered.ShouldNotBeNull();
        var line = delivered.Event.CartDetails.ShouldHaveSingleItem();
        line.ProductId.ShouldBe(productId);
        line.ProductName.ShouldBe("Mango Smoothie");
        line.Price.ShouldBe(12.50m);

        // Later steps read the line back from the saga's stored context.
        saved.ShouldNotBeNull();
        var context = JsonSerializer.Deserialize<CartCheckedOutEvent>(
            saved.ContextData, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        context.ShouldNotBeNull();
        var contextLine = context.CartDetails.ShouldHaveSingleItem();
        contextLine.ProductName.ShouldBe("Mango Smoothie");
        contextLine.Price.ShouldBe(12.50m);
    }

    [Fact]
    public async Task OnStockReservedAsync_When_StockReserved_Then_PublishesPaymentCommandWithTokenAndLast4()
    {
        // Arrange
        var saga = CreateSaga(OrderStatus.OrderCreated);

        // Act
        await _orchestrator.OnStockReservedAsync(new StockReservedEvent(saga.Id, saga.OrderId!.Value), CancellationToken.None);

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.StockReserved]);
        _outboxMock.Verify(o => o.EnqueueAsync(It.Is<CreatePaymentCommand>(c =>
            c.CorrelationId == saga.Id &&
            c.OrderId == saga.OrderId &&
            c.OrderTotal == 42.50m &&
            c.PaymentToken == PaymentToken &&
            c.CardLast4 == "1111" &&
            c.Email == "user@example.com"), It.IsAny<CancellationToken>()), Times.Once);
        _calls.ShouldBe(["enqueue CreatePaymentCommand", "save"]);
        AssertEnqueuedOnceWithStepId<CreatePaymentCommand>(c => c.Id, saga.Id, SagaCommandId.CreatePayment);
    }

    [Fact]
    public async Task StartAsync_When_PreTokenMessageArrives_Then_StartsSagaAndStoresNoCardData()
    {
        // Arrange - a CartCheckedOutEvent queued before SEC-PCI-001, read as the event bus reads it.
        CheckoutSagaState? saved = null;
        _sagaRepositoryMock
            .Setup(r => r.TryStartAsync(It.IsAny<CheckoutSagaState>(), It.IsAny<CancellationToken>()))
            .Callback<CheckoutSagaState, CancellationToken>((saga, _) => saved = saga)
            .ReturnsAsync(true);
        var enqueued = new List<IntegrationEvent>();
        _outboxMock
            .Setup(o => o.EnqueueAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()))
            .Callback<IntegrationEvent, CancellationToken>((command, _) => enqueued.Add(command))
            .Returns(Task.CompletedTask);

        var json = $$"""
            {"CartId":"{{Guid.NewGuid()}}","UserId":"user-1","CouponCode":"","OrderTotal":42.50,
             "FirstName":"First","LastName":"Last","Email":"user@example.com",
             "CardNumber":"4111111111111111","CVV":"737","ExpiryMonthYear":"12/30","CartTotalItems":1,
             "CartDetails":[{"Id":"{{Guid.NewGuid()}}","Count":1,"ProductId":"{{Guid.NewGuid()}}"}]}
            """;
        var oldShape = JsonSerializer.Deserialize<CartCheckedOutEvent>(json, new EventBusSubscriptionInfo().JsonSerializerOptions);

        // Act
        await _orchestrator.StartAsync(oldShape!, CancellationToken.None);

        // Assert
        saved.ShouldNotBeNull();
        saved.ContextData.ShouldNotContain("4111111111111111");
        saved.ContextData.ShouldNotContain("CVV", Case.Insensitive);
        _outboxMock.Verify(o => o.EnqueueAsync(It.IsAny<CreateOrderCommand>(), It.IsAny<CancellationToken>()), Times.Once);

        // CreateOrderCommand nests the event, and the outbox row stores it as serialised here.
        var outboxContent = OutboxMessage.Create(enqueued.ShouldHaveSingleItem(), null, DateTime.UtcNow).Content;
        outboxContent.ShouldNotBeNull();
        outboxContent.ShouldContain("user@example.com");
        outboxContent.ShouldNotContain("4111111111111111");
        outboxContent.ShouldNotContain("12/30");
        outboxContent.ShouldNotContain("CardNumber", Case.Insensitive);
        outboxContent.ShouldNotContain("CVV", Case.Insensitive);
        outboxContent.ShouldNotContain("ExpiryMonthYear", Case.Insensitive);
    }

    [Fact]
    public async Task OnOrderCreatedAsync_When_ContextPredatesPaymentToken_Then_ReservesStockWithoutThrowing()
    {
        // Arrange
        var (saga, productId) = CreatePreTokenSaga(OrderStatus.Started);

        // Act
        await _orchestrator.OnOrderCreatedAsync(new OrderCreatedEvent(saga.Id, saga.OrderId!.Value), CancellationToken.None);

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.OrderCreated]);
        _outboxMock.Verify(o => o.EnqueueAsync(It.Is<ReserveProductStockCommand>(c =>
            c.CorrelationId == saga.Id && c.Items.Single().ProductId == productId), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task OnStockReservedAsync_When_ContextPredatesPaymentToken_Then_CompensatesInsteadOfPaying()
    {
        // Arrange
        var (saga, productId) = CreatePreTokenSaga(OrderStatus.OrderCreated);

        // Act
        await _orchestrator.OnStockReservedAsync(new StockReservedEvent(saga.Id, saga.OrderId!.Value), CancellationToken.None);

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.PaymentFailed]);
        _calls.ShouldBe(["enqueue ReleaseProductStockCommand", "enqueue CancelOrderCommand", "enqueue CheckoutFailedEvent", "save"]);
        _outboxMock.Verify(o => o.EnqueueAsync(It.IsAny<CreatePaymentCommand>(), It.IsAny<CancellationToken>()), Times.Never);
        _outboxMock.Verify(o => o.EnqueueAsync(It.Is<ReleaseProductStockCommand>(c =>
            c.CorrelationId == saga.Id && c.Items.Single().ProductId == productId && c.Items.Single().Quantity == 2), It.IsAny<CancellationToken>()), Times.Once);
        _outboxMock.Verify(o => o.EnqueueAsync(It.Is<CancelOrderCommand>(c =>
            c.CorrelationId == saga.Id && c.OrderId == saga.OrderId &&
            c.Reason == CheckoutSagaOrchestrator.MissingPaymentTokenReason), It.IsAny<CancellationToken>()), Times.Once);
        AssertEnqueuedOnceWithStepId<ReleaseProductStockCommand>(c => c.Id, saga.Id, SagaCommandId.ReleaseStock);
        AssertEnqueuedOnceWithStepId<CancelOrderCommand>(c => c.Id, saga.Id, SagaCommandId.CancelOrder);
    }

    [Fact]
    public async Task OnPaymentFailedAsync_When_ContextPredatesPaymentToken_Then_ReleasesStockAndCancelsOrder()
    {
        // Arrange - e.g. Payments declined a pre-change CreatePaymentCommand that had no token.
        var (saga, productId) = CreatePreTokenSaga(OrderStatus.StockReserved);

        // Act
        await _orchestrator.OnPaymentFailedAsync(new PaymentFailedEvent(saga.Id, "Payment declined: no payment token"), CancellationToken.None);

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.PaymentFailed]);
        _outboxMock.Verify(o => o.EnqueueAsync(It.Is<ReleaseProductStockCommand>(c =>
            c.CorrelationId == saga.Id && c.Items.Single().ProductId == productId), It.IsAny<CancellationToken>()), Times.Once);
        _outboxMock.Verify(o => o.EnqueueAsync(It.Is<CancelOrderCommand>(c =>
            c.CorrelationId == saga.Id && c.OrderId == saga.OrderId), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task OnStockReservedAsync_When_PreTokenSagaAlreadyCompensated_Then_EnqueuesNothing()
    {
        // Arrange - a replayed StockReservedEvent: the compensation was committed with PaymentFailed.
        var (saga, _) = CreatePreTokenSaga(OrderStatus.PaymentFailed);

        // Act
        await _orchestrator.OnStockReservedAsync(new StockReservedEvent(saga.Id, saga.OrderId!.Value), CancellationToken.None);

        // Assert
        AssertNoSideEffects(saga, OrderStatus.PaymentFailed);
    }

    [Fact]
    public async Task OnStockReservedAsync_When_PreTokenSagaSaveConflictsOnce_Then_EnqueuesCompensationAgainBeforeTheRetriedSave()
    {
        // Arrange - the failed save cleared the change tracker, so the retry must enqueue again.
        var (stale, _) = CreatePreTokenSaga(OrderStatus.OrderCreated);
        var current = CopyOf(stale, OrderStatus.OrderCreated);
        _sagaRepositoryMock.SetupSequence(r => r.GetAsync(stale.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(stale)
            .ReturnsAsync(current);
        _sagaRepositoryMock.Setup(r => r.SaveAsync(stale, It.IsAny<CancellationToken>())).ThrowsAsync(new DbUpdateConcurrencyException());

        // Act
        await _orchestrator.OnStockReservedAsync(new StockReservedEvent(stale.Id, stale.OrderId!.Value), CancellationToken.None);

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.PaymentFailed]);
        _calls.ShouldBe([
            "enqueue ReleaseProductStockCommand", "enqueue CancelOrderCommand", "enqueue CheckoutFailedEvent",
            "enqueue ReleaseProductStockCommand", "enqueue CancelOrderCommand", "enqueue CheckoutFailedEvent", "save"]);
        var cancelId = SagaCommandId.For(stale.Id, SagaCommandId.CancelOrder);
        Enqueued<CancelOrderCommand>().Select(c => c.Id).ShouldBe([cancelId, cancelId]);
        Enqueued<CreatePaymentCommand>().ShouldBeEmpty();
    }

    [Fact]
    public async Task OnStockReservedAsync_When_PreTokenSagaDeliveredTwice_Then_CommitsCompensationOnceWithStepIds()
    {
        // Arrange - real repository and outbox over EF InMemory, one scope per delivery.
        var databaseName = Guid.NewGuid().ToString();
        var sagaId = await SeedSagaAsync(databaseName, OrderStatus.OrderCreated, preToken: true);
        var stockReserved = new StockReservedEvent(sagaId, Guid.NewGuid());

        // Act
        await using (var first = CreateInMemoryDbContext(databaseName))
        {
            await CreateOrchestrator(first).OnStockReservedAsync(stockReserved, CancellationToken.None);
        }

        await using (var second = CreateInMemoryDbContext(databaseName))
        {
            await CreateOrchestrator(second).OnStockReservedAsync(stockReserved, CancellationToken.None);
        }

        // Assert
        await using var dbContext = CreateInMemoryDbContext(databaseName);
        (await dbContext.CheckoutSagaStates.SingleAsync()).StatusId.ShouldBe(OrderStatus.PaymentFailed);
        (await OutboxCommandsAsync<CreatePaymentCommand>(dbContext)).ShouldBeEmpty();
        (await OutboxCommandsAsync<ReleaseProductStockCommand>(dbContext)).ShouldHaveSingleItem()
            .Id.ShouldBe(SagaCommandId.For(sagaId, SagaCommandId.ReleaseStock));
        var cancel = (await OutboxCommandsAsync<CancelOrderCommand>(dbContext)).ShouldHaveSingleItem();
        cancel.Id.ShouldBe(SagaCommandId.For(sagaId, SagaCommandId.CancelOrder));
        cancel.Reason.ShouldBe(CheckoutSagaOrchestrator.MissingPaymentTokenReason);
    }

    [Fact]
    public async Task StartAsync_When_CheckoutIsNew_Then_RecordsSourceEventAndCreatesOrderWithStepId()
    {
        // Arrange
        CheckoutSagaState? started = null;
        _sagaRepositoryMock.Setup(r => r.TryStartAsync(It.IsAny<CheckoutSagaState>(), It.IsAny<CancellationToken>()))
            .Callback<CheckoutSagaState, CancellationToken>((saga, _) => started = saga)
            .ReturnsAsync(true);
        var checkedOut = CreateCheckedOutEvent(Guid.NewGuid());

        // Act
        await _orchestrator.StartAsync(checkedOut, CancellationToken.None);

        // Assert
        var saga = started.ShouldNotBeNull();
        saga.CartId.ShouldBe(checkedOut.CartId);
        saga.SourceEventId.ShouldBe(checkedOut.Id);
        saga.StatusId.ShouldBe(OrderStatus.Started);
        var command = Enqueued<CreateOrderCommand>().ShouldHaveSingleItem();
        command.CorrelationId.ShouldBe(saga.Id);
        command.Id.ShouldBe(SagaCommandId.For(saga.Id, SagaCommandId.CreateOrder));
    }

    [Fact]
    public async Task StartAsync_When_RepositoryRefusesDuplicate_Then_StopsWithoutSaving()
    {
        // Arrange - the refusal itself discards the enqueued command (SagaRepositoryTests).
        _sagaRepositoryMock.Setup(r => r.TryStartAsync(It.IsAny<CheckoutSagaState>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

        // Act
        await _orchestrator.StartAsync(CreateCheckedOutEvent(Guid.NewGuid()), CancellationToken.None);

        // Assert
        _calls.ShouldBe(["enqueue CreateOrderCommand"]);
        _sagaRepositoryMock.Verify(r => r.SaveAsync(It.IsAny<CheckoutSagaState>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task StartAsync_When_EventReplayedWhileSagaStillStarted_Then_EnqueuesNothing()
    {
        // Arrange - the first delivery committed the saga and its CreateOrderCommand together.
        var checkedOut = CreateCheckedOutEvent(Guid.NewGuid());
        var existing = CreateSaga(OrderStatus.Started);
        _sagaRepositoryMock.Setup(r => r.FindBySourceEventIdAsync(checkedOut.Id, It.IsAny<CancellationToken>())).ReturnsAsync(existing);

        // Act
        await _orchestrator.StartAsync(checkedOut, CancellationToken.None);

        // Assert
        _outboxMock.Invocations.ShouldBeEmpty();
        _sagaRepositoryMock.Verify(r => r.TryStartAsync(It.IsAny<CheckoutSagaState>(), It.IsAny<CancellationToken>()), Times.Never);
        _sagaRepositoryMock.Verify(r => r.SaveAsync(It.IsAny<CheckoutSagaState>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task StartAsync_When_EventReplayedAfterSagaMovedOn_Then_EnqueuesNothing()
    {
        // Arrange
        var checkedOut = CreateCheckedOutEvent(Guid.NewGuid());
        var existing = CreateSaga(OrderStatus.OrderCreated);
        _sagaRepositoryMock.Setup(r => r.FindBySourceEventIdAsync(checkedOut.Id, It.IsAny<CancellationToken>())).ReturnsAsync(existing);

        // Act
        await _orchestrator.StartAsync(checkedOut, CancellationToken.None);

        // Assert
        _outboxMock.Invocations.ShouldBeEmpty();
        _sagaRepositoryMock.Verify(r => r.TryStartAsync(It.IsAny<CheckoutSagaState>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task StartAsync_When_EnqueueFailsThenEventRedelivered_Then_StartsOneSagaWithOneCreateOrder()
    {
        // Arrange - each delivery runs in its own scope, so each gets a fresh SagaDbContext.
        var databaseName = Guid.NewGuid().ToString();
        var checkedOut = CreateCheckedOutEvent(Guid.NewGuid());

        // Act
        await using (var first = CreateInMemoryDbContext(databaseName))
        {
            await Should.ThrowAsync<InvalidOperationException>(() =>
                CreateOrchestrator(first, FailingOutbox<CreateOrderCommand>(first)).StartAsync(checkedOut, CancellationToken.None));
        }

        await using (var second = CreateInMemoryDbContext(databaseName))
        {
            await CreateOrchestrator(second).StartAsync(checkedOut, CancellationToken.None);
        }

        // Assert
        await using var dbContext = CreateInMemoryDbContext(databaseName);
        var saga = (await dbContext.CheckoutSagaStates.ToListAsync()).ShouldHaveSingleItem();
        (await OutboxCommandsAsync<CreateOrderCommand>(dbContext)).ShouldHaveSingleItem()
            .Id.ShouldBe(SagaCommandId.For(saga.Id, SagaCommandId.CreateOrder));
    }

    [Fact]
    public async Task StartAsync_When_SameEventDeliveredTwice_Then_KeepsOneSagaAndOneCreateOrder()
    {
        // Arrange
        using var dbContext = CreateInMemoryDbContext();
        var orchestrator = CreateOrchestrator(dbContext);
        var checkedOut = CreateCheckedOutEvent(Guid.NewGuid());

        // Act
        await orchestrator.StartAsync(checkedOut, CancellationToken.None);
        await orchestrator.StartAsync(checkedOut, CancellationToken.None);

        // Assert
        var saga = (await dbContext.CheckoutSagaStates.ToListAsync()).ShouldHaveSingleItem();
        saga.SourceEventId.ShouldBe(checkedOut.Id);
        var command = (await OutboxCommandsAsync<CreateOrderCommand>(dbContext)).ShouldHaveSingleItem();
        command.CorrelationId.ShouldBe(saga.Id);
        command.Id.ShouldBe(SagaCommandId.For(saga.Id, SagaCommandId.CreateOrder));
    }

    [Fact]
    public async Task StartAsync_When_CartCheckedOutTwiceWithNewEventId_Then_StartsOneSagaAndCreatesOneOrder()
    {
        // Arrange: a double-submitted checkout publishes two events for the same cart.
        using var dbContext = CreateInMemoryDbContext();
        var orchestrator = CreateOrchestrator(dbContext);
        var cartId = Guid.NewGuid();

        // Act
        await orchestrator.StartAsync(CreateCheckedOutEvent(cartId), CancellationToken.None);
        await orchestrator.StartAsync(CreateCheckedOutEvent(cartId), CancellationToken.None);

        // Assert
        var saga = (await dbContext.CheckoutSagaStates.ToListAsync()).ShouldHaveSingleItem();
        (await OutboxCommandsAsync<CreateOrderCommand>(dbContext)).ShouldHaveSingleItem().CorrelationId.ShouldBe(saga.Id);
        dbContext.ChangeTracker.Entries<OutboxMessage>().ShouldAllBe(entry => entry.State != EntityState.Added);
    }

    [Fact]
    public async Task StartAsync_When_RefusedEventReplayedAfterCartsSagaCompleted_Then_StartsNoSecondSaga()
    {
        // Arrange: the second submit is refused while the first saga runs; nothing records its id.
        // The later save on the same context would also write any command the refusal left tracked.
        using var dbContext = CreateInMemoryDbContext();
        var orchestrator = CreateOrchestrator(dbContext);
        var cartId = Guid.NewGuid();
        var first = CreateCheckedOutEvent(cartId);
        var second = CreateCheckedOutEvent(cartId);
        await orchestrator.StartAsync(first, CancellationToken.None);
        await orchestrator.StartAsync(second, CancellationToken.None);
        var saga = await dbContext.CheckoutSagaStates.SingleAsync();
        saga.StatusId = OrderStatus.Completed;
        await dbContext.SaveChangesAsync();

        // Act
        await orchestrator.StartAsync(second, CancellationToken.None);

        // Assert
        (await dbContext.CheckoutSagaStates.CountAsync()).ShouldBe(1);
        (await OutboxCommandsAsync<CreateOrderCommand>(dbContext)).ShouldHaveSingleItem().CorrelationId.ShouldBe(saga.Id);
    }

    [Fact]
    public async Task OnOrderCreatedAsync_When_DeliveredTwice_Then_TransitionsOnceAndEnqueuesReserveStockOnce()
    {
        // Arrange
        var saga = CreateSaga(OrderStatus.Started);
        var orderId = Guid.NewGuid();
        var orderCreated = new OrderCreatedEvent(saga.Id, orderId);

        // Act
        await _orchestrator.OnOrderCreatedAsync(orderCreated, CancellationToken.None);
        await _orchestrator.OnOrderCreatedAsync(orderCreated, CancellationToken.None);

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.OrderCreated]);
        saga.OrderId.ShouldBe(orderId);
        AssertEnqueuedOnceWithStepId<ReserveProductStockCommand>(c => c.Id, saga.Id, SagaCommandId.ReserveStock);
        _outboxMock.Invocations.Count.ShouldBe(1);
    }

    [Fact]
    public async Task OnStockReservedAsync_When_DeliveredTwice_Then_TransitionsOnceAndEnqueuesPaymentOnce()
    {
        // Arrange
        var saga = CreateSaga(OrderStatus.OrderCreated);
        var stockReserved = new StockReservedEvent(saga.Id, saga.OrderId!.Value);

        // Act
        await _orchestrator.OnStockReservedAsync(stockReserved, CancellationToken.None);
        await _orchestrator.OnStockReservedAsync(stockReserved, CancellationToken.None);

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.StockReserved]);
        AssertEnqueuedOnceWithStepId<CreatePaymentCommand>(c => c.Id, saga.Id, SagaCommandId.CreatePayment);
        _outboxMock.Invocations.Count.ShouldBe(1);
    }

    [Fact]
    public async Task OnPaymentSucceededAsync_When_DeliveredTwice_Then_TransitionsOnceAndEnqueuesCompleteOrderOnce()
    {
        // Arrange
        var saga = CreateSaga(OrderStatus.StockReserved);
        var paymentSucceeded = new PaymentSucceededEvent(saga.Id);

        // Act
        await _orchestrator.OnPaymentSucceededAsync(paymentSucceeded, CancellationToken.None);
        await _orchestrator.OnPaymentSucceededAsync(paymentSucceeded, CancellationToken.None);

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.CompletingOrder]);
        AssertEnqueuedOnceWithStepId<CompleteOrderCommand>(c => c.Id, saga.Id, SagaCommandId.CompleteOrder);
        _outboxMock.Invocations.Count.ShouldBe(1);
    }

    [Fact]
    public async Task OnStockFailedAsync_When_DeliveredTwice_Then_TransitionsOnceAndEnqueuesCancelOrderOnce()
    {
        // Arrange
        var saga = CreateSaga(OrderStatus.OrderCreated);
        var stockFailed = new StockReservationFailedEvent(saga.Id, saga.OrderId!.Value, "Out of stock");

        // Act
        await _orchestrator.OnStockFailedAsync(stockFailed, CancellationToken.None);
        await _orchestrator.OnStockFailedAsync(stockFailed, CancellationToken.None);

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.StockReservedFailed]);
        AssertEnqueuedOnceWithStepId<CancelOrderCommand>(c => c.Id, saga.Id, SagaCommandId.CancelOrder);
        AssertEnqueuedOnceWithStepId<CheckoutFailedEvent>(e => e.Id, saga.Id, SagaCommandId.CheckoutFailed);
        _outboxMock.Invocations.Count.ShouldBe(2);
    }

    [Fact]
    public async Task OnPaymentFailedAsync_When_DeliveredTwice_Then_TransitionsOnceAndEnqueuesCompensationOnce()
    {
        // Arrange
        var saga = CreateSaga(OrderStatus.StockReserved);
        var paymentFailed = new PaymentFailedEvent(saga.Id, "Card declined");

        // Act
        await _orchestrator.OnPaymentFailedAsync(paymentFailed, CancellationToken.None);
        await _orchestrator.OnPaymentFailedAsync(paymentFailed, CancellationToken.None);

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.PaymentFailed]);
        AssertEnqueuedOnceWithStepId<ReleaseProductStockCommand>(c => c.Id, saga.Id, SagaCommandId.ReleaseStock);
        AssertEnqueuedOnceWithStepId<CancelOrderCommand>(c => c.Id, saga.Id, SagaCommandId.CancelOrder);
        AssertEnqueuedOnceWithStepId<CheckoutFailedEvent>(e => e.Id, saga.Id, SagaCommandId.CheckoutFailed);
        _outboxMock.Invocations.Count.ShouldBe(3);
    }

    [Fact]
    public async Task OnPaymentSucceededAsync_When_SagaAlreadyCompleted_Then_EnqueuesNothingAndSavesNothing()
    {
        // Arrange - its CompleteOrderCommand was committed with CompletingOrder, which led here.
        var saga = CreateSaga(OrderStatus.Completed);

        // Act
        await _orchestrator.OnPaymentSucceededAsync(new PaymentSucceededEvent(saga.Id), CancellationToken.None);

        // Assert
        AssertNoSideEffects(saga, OrderStatus.Completed);
    }

    [Fact]
    public async Task OnPaymentFailedAsync_When_EnqueueFailsThenEventRedelivered_Then_CommitsCompensationOnceWithStepIds()
    {
        // Arrange: the first delivery fails after enqueueing the release but before its save, so the
        // message is dead-lettered and later replayed in a new scope.
        var databaseName = Guid.NewGuid().ToString();
        var sagaId = await SeedSagaAsync(databaseName, OrderStatus.StockReserved);
        var paymentFailed = new PaymentFailedEvent(sagaId, "Card declined");

        // Act
        await using (var first = CreateInMemoryDbContext(databaseName))
        {
            await Should.ThrowAsync<InvalidOperationException>(() =>
                CreateOrchestrator(first, FailingOutbox<CancelOrderCommand>(first)).OnPaymentFailedAsync(paymentFailed, CancellationToken.None));
        }

        await using (var second = CreateInMemoryDbContext(databaseName))
        {
            await CreateOrchestrator(second).OnPaymentFailedAsync(paymentFailed, CancellationToken.None);
        }

        // Assert
        await using var dbContext = CreateInMemoryDbContext(databaseName);
        (await dbContext.CheckoutSagaStates.SingleAsync()).StatusId.ShouldBe(OrderStatus.PaymentFailed);
        (await OutboxCommandsAsync<ReleaseProductStockCommand>(dbContext)).ShouldHaveSingleItem()
            .Id.ShouldBe(SagaCommandId.For(sagaId, SagaCommandId.ReleaseStock));
        (await OutboxCommandsAsync<CancelOrderCommand>(dbContext)).ShouldHaveSingleItem()
            .Id.ShouldBe(SagaCommandId.For(sagaId, SagaCommandId.CancelOrder));
    }

    [Fact]
    public async Task OnStockFailedAsync_When_EnqueueFailsThenEventRedelivered_Then_CommitsCancelOrderOnceWithStepId()
    {
        // Arrange
        var databaseName = Guid.NewGuid().ToString();
        var sagaId = await SeedSagaAsync(databaseName, OrderStatus.OrderCreated);
        var stockFailed = new StockReservationFailedEvent(sagaId, Guid.NewGuid(), "Out of stock");

        // Act
        await using (var first = CreateInMemoryDbContext(databaseName))
        {
            await Should.ThrowAsync<InvalidOperationException>(() =>
                CreateOrchestrator(first, FailingOutbox<CancelOrderCommand>(first)).OnStockFailedAsync(stockFailed, CancellationToken.None));
        }

        await using (var second = CreateInMemoryDbContext(databaseName))
        {
            await CreateOrchestrator(second).OnStockFailedAsync(stockFailed, CancellationToken.None);
        }

        // Assert
        await using var dbContext = CreateInMemoryDbContext(databaseName);
        (await dbContext.CheckoutSagaStates.SingleAsync()).StatusId.ShouldBe(OrderStatus.StockReservedFailed);
        (await OutboxCommandsAsync<CancelOrderCommand>(dbContext)).ShouldHaveSingleItem()
            .Id.ShouldBe(SagaCommandId.For(sagaId, SagaCommandId.CancelOrder));
    }

    [Theory]
    [InlineData(OrderStatus.StockReserved)]
    [InlineData(OrderStatus.Completed)]
    [InlineData(OrderStatus.PaymentFailed)]
    public async Task OnOrderCreatedAsync_When_EventIsOutOfOrder_Then_DoesNothing(OrderStatus status)
    {
        // Arrange
        var saga = CreateSaga(status);

        // Act
        await _orchestrator.OnOrderCreatedAsync(new OrderCreatedEvent(saga.Id, Guid.NewGuid()), CancellationToken.None);

        // Assert
        AssertNoSideEffects(saga, status);
    }

    [Theory]
    [InlineData(OrderStatus.Started)]
    [InlineData(OrderStatus.StockReservedFailed)]
    [InlineData(OrderStatus.Completed)]
    public async Task OnStockReservedAsync_When_EventIsOutOfOrder_Then_DoesNothing(OrderStatus status)
    {
        // Arrange
        var saga = CreateSaga(status);

        // Act
        await _orchestrator.OnStockReservedAsync(new StockReservedEvent(saga.Id, saga.OrderId!.Value), CancellationToken.None);

        // Assert
        AssertNoSideEffects(saga, status);
    }

    [Theory]
    [InlineData(OrderStatus.Started)]
    [InlineData(OrderStatus.StockReservedFailed)]
    public async Task OnStockReservedAsync_When_PreTokenSagaEventIsOutOfOrder_Then_DoesNothing(OrderStatus status)
    {
        // Arrange - the no-token step has the same guard as the paying one.
        var (saga, _) = CreatePreTokenSaga(status);

        // Act
        await _orchestrator.OnStockReservedAsync(new StockReservedEvent(saga.Id, saga.OrderId!.Value), CancellationToken.None);

        // Assert
        AssertNoSideEffects(saga, status);
    }

    [Theory]
    [InlineData(OrderStatus.Started)]
    [InlineData(OrderStatus.StockReserved)]
    [InlineData(OrderStatus.Completed)]
    public async Task OnStockFailedAsync_When_EventIsOutOfOrder_Then_DoesNothing(OrderStatus status)
    {
        // Arrange
        var saga = CreateSaga(status);

        // Act
        await _orchestrator.OnStockFailedAsync(new StockReservationFailedEvent(saga.Id, saga.OrderId!.Value, "Out of stock"), CancellationToken.None);

        // Assert
        AssertNoSideEffects(saga, status);
    }

    [Theory]
    [InlineData(OrderStatus.OrderCreated)]
    [InlineData(OrderStatus.StockReservedFailed)]
    [InlineData(OrderStatus.PaymentFailed)]
    public async Task OnPaymentSucceededAsync_When_EventIsOutOfOrder_Then_DoesNothing(OrderStatus status)
    {
        // Arrange
        var saga = CreateSaga(status);

        // Act
        await _orchestrator.OnPaymentSucceededAsync(new PaymentSucceededEvent(saga.Id), CancellationToken.None);

        // Assert
        AssertNoSideEffects(saga, status);
    }

    [Theory]
    [InlineData(OrderStatus.OrderCreated)]
    [InlineData(OrderStatus.StockReservedFailed)]
    [InlineData(OrderStatus.Completed)]
    public async Task OnPaymentFailedAsync_When_EventIsOutOfOrder_Then_DoesNothing(OrderStatus status)
    {
        // Arrange
        var saga = CreateSaga(status);

        // Act
        await _orchestrator.OnPaymentFailedAsync(new PaymentFailedEvent(saga.Id, "Card declined"), CancellationToken.None);

        // Assert
        AssertNoSideEffects(saga, status);
    }

    [Fact]
    public async Task OnPaymentSucceededAsync_When_ConcurrentDeliveryWinsTheSave_Then_RechecksWithoutSecondTransition()
    {
        // Arrange: the first read is stale; after the conflict the reload shows the other delivery's
        // transition, whose CompleteOrderCommand is already committed.
        var stale = CreateSaga(OrderStatus.StockReserved);
        var current = CopyOf(stale, OrderStatus.CompletingOrder);
        _sagaRepositoryMock.SetupSequence(r => r.GetAsync(stale.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(stale)
            .ReturnsAsync(current);
        _sagaRepositoryMock.Setup(r => r.SaveAsync(stale, It.IsAny<CancellationToken>())).ThrowsAsync(new DbUpdateConcurrencyException());

        // Act
        await _orchestrator.OnPaymentSucceededAsync(new PaymentSucceededEvent(stale.Id), CancellationToken.None);

        // Assert: only the losing attempt enqueued. The real repository discards that command with
        // the failed save (SagaRepositoryTests); the mock only shows no second enqueue follows.
        _sagaRepositoryMock.Verify(r => r.GetAsync(stale.Id, It.IsAny<CancellationToken>()), Times.Exactly(2));
        _savedStatuses.ShouldBeEmpty();
        _calls.ShouldBe(["enqueue CompleteOrderCommand"]);
        Enqueued<CompleteOrderCommand>().ShouldHaveSingleItem()
            .Id.ShouldBe(SagaCommandId.For(stale.Id, SagaCommandId.CompleteOrder));
    }

    [Fact]
    public async Task OnStockReservedAsync_When_ConcurrentStockFailureWinsTheSave_Then_RechecksAndSavesNothing()
    {
        // Arrange
        var stale = CreateSaga(OrderStatus.OrderCreated);
        var current = CopyOf(stale, OrderStatus.StockReservedFailed);
        _sagaRepositoryMock.SetupSequence(r => r.GetAsync(stale.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(stale)
            .ReturnsAsync(current);
        _sagaRepositoryMock.Setup(r => r.SaveAsync(stale, It.IsAny<CancellationToken>())).ThrowsAsync(new DbUpdateConcurrencyException());

        // Act
        await _orchestrator.OnStockReservedAsync(new StockReservedEvent(stale.Id, stale.OrderId!.Value), CancellationToken.None);

        // Assert: only the losing attempt enqueued the payment; the real repository discards it with
        // the failed save (SagaRepositoryTests).
        _sagaRepositoryMock.Verify(r => r.GetAsync(stale.Id, It.IsAny<CancellationToken>()), Times.Exactly(2));
        _savedStatuses.ShouldBeEmpty();
        _calls.ShouldBe(["enqueue CreatePaymentCommand"]);
    }

    [Fact]
    public async Task OnOrderCreatedAsync_When_SaveConflictsOnce_Then_EnqueuesReserveStockAgainBeforeTheRetriedSave()
    {
        // Arrange: an unrelated update moved xmin on; the reload still shows Started. The failed
        // save cleared the change tracker, so the retry must enqueue the command again.
        var stale = CreateSaga(OrderStatus.Started);
        var current = CopyOf(stale, OrderStatus.Started);
        _sagaRepositoryMock.SetupSequence(r => r.GetAsync(stale.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(stale)
            .ReturnsAsync(current);
        _sagaRepositoryMock.Setup(r => r.SaveAsync(stale, It.IsAny<CancellationToken>())).ThrowsAsync(new DbUpdateConcurrencyException());

        // Act
        await _orchestrator.OnOrderCreatedAsync(new OrderCreatedEvent(stale.Id, Guid.NewGuid()), CancellationToken.None);

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.OrderCreated]);
        _calls.ShouldBe(["enqueue ReserveProductStockCommand", "enqueue ReserveProductStockCommand", "save"]);
        var expectedId = SagaCommandId.For(stale.Id, SagaCommandId.ReserveStock);
        Enqueued<ReserveProductStockCommand>().Select(c => c.Id).ShouldBe([expectedId, expectedId]);
    }

    [Fact]
    public async Task OnOrderCreatedAsync_When_FirstSaveConflicts_Then_CommitsOneReserveStockWithStepId()
    {
        // Arrange: the real repository and outbox on one context; the first save loses to a
        // concurrent update, so the retry runs on a cleared change tracker.
        var databaseName = Guid.NewGuid().ToString();
        var sagaId = await SeedSagaAsync(databaseName, OrderStatus.Started);
        var failNextSave = new FailNextSaveInterceptor();
        await using var dbContext = CreateInMemoryDbContext(databaseName, failNextSave);
        failNextSave.Exception = new DbUpdateConcurrencyException("xmin changed");

        // Act
        await CreateOrchestrator(dbContext).OnOrderCreatedAsync(new OrderCreatedEvent(sagaId, Guid.NewGuid()), CancellationToken.None);

        // Assert
        await using var check = CreateInMemoryDbContext(databaseName);
        (await check.CheckoutSagaStates.SingleAsync()).StatusId.ShouldBe(OrderStatus.OrderCreated);
        (await OutboxCommandsAsync<ReserveProductStockCommand>(check)).ShouldHaveSingleItem()
            .Id.ShouldBe(SagaCommandId.For(sagaId, SagaCommandId.ReserveStock));
        (await check.Set<OutboxMessage>().CountAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task OnStockReservedAsync_When_EverySaveConflicts_Then_ThrowsAfterMaxAttemptsAndSavesNothing()
    {
        // Arrange
        var saga = CreateSaga(OrderStatus.OrderCreated);
        _sagaRepositoryMock.Setup(r => r.GetAsync(saga.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => CopyOf(saga, OrderStatus.OrderCreated));
        _sagaRepositoryMock.Setup(r => r.SaveAsync(It.IsAny<CheckoutSagaState>(), It.IsAny<CancellationToken>())).ThrowsAsync(new DbUpdateConcurrencyException());

        // Act
        var act = () => _orchestrator.OnStockReservedAsync(new StockReservedEvent(saga.Id, saga.OrderId!.Value), CancellationToken.None);

        // Assert: one enqueue per attempt; with the real repository each is discarded with its
        // failed save (SagaRepositoryTests).
        await act.ShouldThrowAsync<DbUpdateConcurrencyException>();
        _sagaRepositoryMock.Verify(r => r.GetAsync(saga.Id, It.IsAny<CancellationToken>()), Times.Exactly(CheckoutSagaOrchestrator.MaxTransitionAttempts));
        _savedStatuses.ShouldBeEmpty();
        Enqueued<CreatePaymentCommand>().Count.ShouldBe(CheckoutSagaOrchestrator.MaxTransitionAttempts);
    }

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

    private static CheckoutSagaOrchestrator CreateOrchestrator(SagaDbContext dbContext, IOutbox? outbox = null) =>
        new(outbox ?? new DbContextOutbox(dbContext), new SagaRepository(dbContext), NullLogger<CheckoutSagaOrchestrator>.Instance);

    /// <summary>The real outbox over <paramref name="dbContext"/>, except that enqueueing a <typeparamref name="TCommand"/> fails.</summary>
    private static IOutbox FailingOutbox<TCommand>(SagaDbContext dbContext)
    {
        var outbox = new DbContextOutbox(dbContext);
        var failing = new Mock<IOutbox>();
        failing
            .Setup(o => o.EnqueueAsync(It.IsAny<IntegrationEvent>(), It.IsAny<CancellationToken>()))
            .Returns((IntegrationEvent command, CancellationToken cancellationToken) => command is TCommand
                ? Task.FromException(new InvalidOperationException("Database unavailable"))
                : outbox.EnqueueAsync(command, cancellationToken));
        return failing.Object;
    }

    private static SagaDbContext CreateInMemoryDbContext(string? databaseName = null, FailNextSaveInterceptor? failNextSave = null)
    {
        var options = new DbContextOptionsBuilder<SagaDbContext>()
            .UseInMemoryDatabase(databaseName: databaseName ?? Guid.NewGuid().ToString());
        if (failNextSave is not null)
        {
            options.AddInterceptors(failNextSave);
        }

        return new SagaDbContext(options.Options);
    }

    private static async Task<Guid> SeedSagaAsync(string databaseName, OrderStatus status, bool preToken = false)
    {
        await using var dbContext = CreateInMemoryDbContext(databaseName);
        var checkedOut = CreateCheckedOutEvent(Guid.NewGuid());
        if (preToken)
        {
            checkedOut.PaymentToken = null;
            checkedOut.CardLast4 = null;
        }

        var saga = new CheckoutSagaState
        {
            Id = Guid.NewGuid(),
            CartId = checkedOut.CartId,
            SourceEventId = checkedOut.Id,
            OrderId = Guid.NewGuid(),
            UserId = checkedOut.UserId,
            StatusId = status,
            ContextData = JsonSerializer.Serialize(checkedOut),
        };
        dbContext.CheckoutSagaStates.Add(saga);
        await dbContext.SaveChangesAsync();
        return saga.Id;
    }

    private static async Task<List<T>> OutboxCommandsAsync<T>(SagaDbContext dbContext) =>
        (await dbContext.Set<OutboxMessage>().AsNoTracking().ToListAsync())
            .Select(message => message.Deserialize())
            .OfType<T>()
            .ToList();

    /// <summary>
    /// A saga whose ContextData was written before SEC-PCI-001 and then scrubbed by the
    /// ScrubCardDataFromContext migration: no card keys, and no PaymentToken or CardLast4 either.
    /// </summary>
    private (CheckoutSagaState Saga, Guid ProductId) CreatePreTokenSaga(OrderStatus status)
    {
        var cartId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var contextData = $$"""
            {"CartId":"{{cartId}}","UserId":"user-1","CouponCode":"","DiscountTotal":0,"OrderTotal":42.50,
             "FirstName":"First","LastName":"Last","PickupDate":"2026-12-01T10:00:00","Phone":null,
             "Email":"user@example.com","CartTotalItems":2,
             "CartDetails":[{"Id":"{{Guid.NewGuid()}}","CartHeaderId":"{{cartId}}","Count":2,"ProductId":"{{productId}}"}],
             "Id":"{{Guid.NewGuid()}}","CreationDate":"2026-12-01T09:00:00Z"}
            """;

        var saga = new CheckoutSagaState
        {
            Id = Guid.NewGuid(),
            CartId = cartId,
            OrderId = Guid.NewGuid(),
            UserId = "user-1",
            StatusId = status,
            ContextData = contextData,
        };

        _sagaRepositoryMock.Setup(r => r.GetAsync(saga.Id, It.IsAny<CancellationToken>())).ReturnsAsync(saga);
        return (saga, productId);
    }

    private static CheckoutSagaState CopyOf(CheckoutSagaState saga, OrderStatus status) => new()
    {
        Id = saga.Id,
        CartId = saga.CartId,
        OrderId = saga.OrderId,
        UserId = saga.UserId,
        StatusId = status,
        ContextData = saga.ContextData,
    };

    private static CartCheckedOutEvent CreateCheckedOutEvent(Guid cartId) => new()
    {
        CartId = cartId,
        UserId = "user-1",
        CouponCode = "",
        FirstName = "First",
        LastName = "Last",
        Email = "user@example.com",
        PaymentToken = PaymentToken,
        CardLast4 = "1111",
        OrderTotal = 10m,
        CartDetails = [new CartCheckedOutEvent.CartDetailsDto { ProductId = Guid.NewGuid(), Count = 2 }],
    };

    private CheckoutSagaState CreateSaga(OrderStatus status)
    {
        var cartId = Guid.NewGuid();
        var checkedOut = new CartCheckedOutEvent
        {
            CartId = cartId,
            UserId = "user-1",
            CouponCode = "",
            FirstName = "First",
            LastName = "Last",
            Email = "user@example.com",
            OrderTotal = 42.50m,
            PaymentToken = PaymentToken,
            CardLast4 = "1111",
            CartDetails = [new CartCheckedOutEvent.CartDetailsDto { ProductId = Guid.NewGuid(), Count = 2 }],
        };

        var saga = new CheckoutSagaState
        {
            Id = Guid.NewGuid(),
            CartId = cartId,
            OrderId = Guid.NewGuid(),
            UserId = "user-1",
            StatusId = status,
            ContextData = JsonSerializer.Serialize(checkedOut),
        };

        _sagaRepositoryMock.Setup(r => r.GetAsync(saga.Id, It.IsAny<CancellationToken>())).ReturnsAsync(saga);
        return saga;
    }
}
