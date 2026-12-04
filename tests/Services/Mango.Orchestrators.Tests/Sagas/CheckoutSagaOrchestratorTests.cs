using System.Text.Json;

namespace Mango.Orchestrators.Tests.Sagas;

public class CheckoutSagaOrchestratorTests
{
    private readonly Mock<IEventBus> _eventBusMock = new();
    private readonly Mock<ISagaRepository> _sagaRepositoryMock = new();
    private readonly List<OrderStatus> _savedStatuses = [];
    private readonly CheckoutSagaOrchestrator _orchestrator;

    public CheckoutSagaOrchestratorTests()
    {
        // The orchestrator mutates the saga instance it loaded, so record the status at save time.
        _sagaRepositoryMock
            .Setup(r => r.SaveAsync(It.IsAny<CheckoutSagaState>()))
            .Callback<CheckoutSagaState>(saga => _savedStatuses.Add(saga.StatusId))
            .Returns(Task.CompletedTask);

        _orchestrator = new CheckoutSagaOrchestrator(
            _eventBusMock.Object,
            _sagaRepositoryMock.Object,
            NullLogger<CheckoutSagaOrchestrator>.Instance);
    }

    [Fact]
    public async Task OnStockFailedAsync_When_StockReservationFails_Then_SavesStockReservedFailedAndCancelsOrder()
    {
        // Arrange
        var saga = CreateSaga(OrderStatus.OrderCreated);

        // Act
        await _orchestrator.OnStockFailedAsync(new StockReservationFailedEvent(saga.Id, saga.OrderId!.Value, "Out of stock"));

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.StockReservedFailed]);
        _eventBusMock.Verify(b => b.PublishAsync(It.Is<CancelOrderCommand>(c =>
            c.CorrelationId == saga.Id && c.OrderId == saga.OrderId)), Times.Once);
    }

    [Fact]
    public async Task OnPaymentFailedAsync_When_PaymentFails_Then_SavesPaymentFailedAndCompensates()
    {
        // Arrange
        var saga = CreateSaga(OrderStatus.StockReserved);

        // Act
        await _orchestrator.OnPaymentFailedAsync(new PaymentFailedEvent(saga.Id, "Card declined"));

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.PaymentFailed]);
        _eventBusMock.Verify(b => b.PublishAsync(It.Is<ReleaseProductStockCommand>(c =>
            c.CorrelationId == saga.Id)), Times.Once);
        _eventBusMock.Verify(b => b.PublishAsync(It.Is<CancelOrderCommand>(c =>
            c.CorrelationId == saga.Id && c.OrderId == saga.OrderId)), Times.Once);
    }

    [Fact]
    public async Task StartAsync_When_CheckoutIsNew_Then_RecordsSourceEventAndCreatesOrderWithStepId()
    {
        // Arrange
        CheckoutSagaState? started = null;
        _sagaRepositoryMock.Setup(r => r.TryStartAsync(It.IsAny<CheckoutSagaState>()))
            .Callback<CheckoutSagaState>(saga => started = saga)
            .ReturnsAsync(true);
        var checkedOut = CreateCheckedOutEvent(Guid.NewGuid());

        // Act
        await _orchestrator.StartAsync(checkedOut);

        // Assert
        var saga = started.ShouldNotBeNull();
        saga.CartId.ShouldBe(checkedOut.CartId);
        saga.SourceEventId.ShouldBe(checkedOut.Id);
        saga.StatusId.ShouldBe(OrderStatus.Started);
        var command = Published<CreateOrderCommand>().ShouldHaveSingleItem();
        command.CorrelationId.ShouldBe(saga.Id);
        command.Id.ShouldBe(SagaCommandId.For(saga.Id, SagaCommandId.CreateOrder));
    }

    [Fact]
    public async Task StartAsync_When_RepositoryRefusesDuplicate_Then_PublishesNothing()
    {
        // Arrange
        _sagaRepositoryMock.Setup(r => r.TryStartAsync(It.IsAny<CheckoutSagaState>())).ReturnsAsync(false);

        // Act
        await _orchestrator.StartAsync(CreateCheckedOutEvent(Guid.NewGuid()));

        // Assert
        _eventBusMock.Invocations.ShouldBeEmpty();
    }

    [Fact]
    public async Task StartAsync_When_EventReplayedWhileSagaStillStarted_Then_RepublishesCreateOrderWithSameId()
    {
        // Arrange: the first delivery saved the saga; whether its publish got out is unknown.
        var checkedOut = CreateCheckedOutEvent(Guid.NewGuid());
        var existing = CreateSaga(OrderStatus.Started);
        _sagaRepositoryMock.Setup(r => r.FindBySourceEventIdAsync(checkedOut.Id)).ReturnsAsync(existing);

        // Act
        await _orchestrator.StartAsync(checkedOut);

        // Assert
        var command = Published<CreateOrderCommand>().ShouldHaveSingleItem();
        command.CorrelationId.ShouldBe(existing.Id);
        command.Id.ShouldBe(SagaCommandId.For(existing.Id, SagaCommandId.CreateOrder));
        _sagaRepositoryMock.Verify(r => r.TryStartAsync(It.IsAny<CheckoutSagaState>()), Times.Never);
        _sagaRepositoryMock.Verify(r => r.SaveAsync(It.IsAny<CheckoutSagaState>()), Times.Never);
    }

    [Fact]
    public async Task StartAsync_When_EventReplayedAfterSagaMovedOn_Then_PublishesNothing()
    {
        // Arrange
        var checkedOut = CreateCheckedOutEvent(Guid.NewGuid());
        var existing = CreateSaga(OrderStatus.OrderCreated);
        _sagaRepositoryMock.Setup(r => r.FindBySourceEventIdAsync(checkedOut.Id)).ReturnsAsync(existing);

        // Act
        await _orchestrator.StartAsync(checkedOut);

        // Assert
        _eventBusMock.Invocations.ShouldBeEmpty();
        _sagaRepositoryMock.Verify(r => r.TryStartAsync(It.IsAny<CheckoutSagaState>()), Times.Never);
    }

    [Fact]
    public async Task StartAsync_When_PublishFailedThenEventRedelivered_Then_RepublishesCreateOrderWithSameId()
    {
        // Arrange
        using var dbContext = CreateInMemoryDbContext();
        var orchestrator = CreateOrchestrator(dbContext);
        var checkedOut = CreateCheckedOutEvent(Guid.NewGuid());
        _eventBusMock.SetupSequence(b => b.PublishAsync(It.IsAny<CreateOrderCommand>()))
            .ThrowsAsync(new InvalidOperationException("Broker unavailable"))
            .Returns(Task.CompletedTask);

        // Act
        await Should.ThrowAsync<InvalidOperationException>(() => orchestrator.StartAsync(checkedOut));
        await orchestrator.StartAsync(checkedOut);

        // Assert
        var saga = (await dbContext.CheckoutSagaStates.ToListAsync()).ShouldHaveSingleItem();
        Published<CreateOrderCommand>().Select(c => c.Id)
            .ShouldBe([SagaCommandId.For(saga.Id, SagaCommandId.CreateOrder), SagaCommandId.For(saga.Id, SagaCommandId.CreateOrder)]);
    }

    [Fact]
    public async Task StartAsync_When_SameEventDeliveredTwice_Then_KeepsOneSagaAndRepublishesSameCreateOrder()
    {
        // Arrange
        using var dbContext = CreateInMemoryDbContext();
        var orchestrator = CreateOrchestrator(dbContext);
        var checkedOut = CreateCheckedOutEvent(Guid.NewGuid());

        // Act
        await orchestrator.StartAsync(checkedOut);
        await orchestrator.StartAsync(checkedOut);

        // Assert: Orders.API drops the second command on its id.
        var saga = (await dbContext.CheckoutSagaStates.ToListAsync()).ShouldHaveSingleItem();
        saga.SourceEventId.ShouldBe(checkedOut.Id);
        var commands = Published<CreateOrderCommand>();
        commands.Count.ShouldBe(2);
        commands.ShouldAllBe(c => c.CorrelationId == saga.Id && c.Id == SagaCommandId.For(saga.Id, SagaCommandId.CreateOrder));
    }

    [Fact]
    public async Task StartAsync_When_CartCheckedOutTwiceWithNewEventId_Then_StartsOneSagaAndCreatesOneOrder()
    {
        // Arrange: a double-submitted checkout publishes two events for the same cart.
        using var dbContext = CreateInMemoryDbContext();
        var orchestrator = CreateOrchestrator(dbContext);
        var cartId = Guid.NewGuid();

        // Act
        await orchestrator.StartAsync(CreateCheckedOutEvent(cartId));
        await orchestrator.StartAsync(CreateCheckedOutEvent(cartId));

        // Assert
        var saga = (await dbContext.CheckoutSagaStates.ToListAsync()).ShouldHaveSingleItem();
        Published<CreateOrderCommand>().ShouldHaveSingleItem().CorrelationId.ShouldBe(saga.Id);
    }

    [Fact]
    public async Task StartAsync_When_RefusedEventReplayedAfterCartsSagaCompleted_Then_StartsNoSecondSaga()
    {
        // Arrange: the second submit is refused while the first saga runs; nothing records its id.
        using var dbContext = CreateInMemoryDbContext();
        var orchestrator = CreateOrchestrator(dbContext);
        var cartId = Guid.NewGuid();
        var first = CreateCheckedOutEvent(cartId);
        var second = CreateCheckedOutEvent(cartId);
        await orchestrator.StartAsync(first);
        await orchestrator.StartAsync(second);
        var saga = await dbContext.CheckoutSagaStates.SingleAsync();
        saga.StatusId = OrderStatus.Completed;
        await dbContext.SaveChangesAsync();

        // Act
        await orchestrator.StartAsync(second);

        // Assert
        (await dbContext.CheckoutSagaStates.CountAsync()).ShouldBe(1);
        Published<CreateOrderCommand>().ShouldHaveSingleItem().CorrelationId.ShouldBe(saga.Id);
    }

    [Fact]
    public async Task OnOrderCreatedAsync_When_DeliveredTwice_Then_TransitionsOnceAndRepublishesSameReserveStock()
    {
        // Arrange
        var saga = CreateSaga(OrderStatus.Started);
        var orderId = Guid.NewGuid();
        var orderCreated = new OrderCreatedEvent(saga.Id, orderId);

        // Act
        await _orchestrator.OnOrderCreatedAsync(orderCreated);
        await _orchestrator.OnOrderCreatedAsync(orderCreated);

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.OrderCreated]);
        saga.OrderId.ShouldBe(orderId);
        AssertPublishedTwiceWithSameId<ReserveProductStockCommand>(c => c.Id, saga.Id, SagaCommandId.ReserveStock);
        _eventBusMock.Invocations.Count.ShouldBe(2);
    }

    [Fact]
    public async Task OnStockReservedAsync_When_DeliveredTwice_Then_TransitionsOnceAndRepublishesSamePayment()
    {
        // Arrange
        var saga = CreateSaga(OrderStatus.OrderCreated);
        var stockReserved = new StockReservedEvent(saga.Id, saga.OrderId!.Value);

        // Act
        await _orchestrator.OnStockReservedAsync(stockReserved);
        await _orchestrator.OnStockReservedAsync(stockReserved);

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.StockReserved]);
        AssertPublishedTwiceWithSameId<CreatePaymentCommand>(c => c.Id, saga.Id, SagaCommandId.CreatePayment);
        _eventBusMock.Invocations.Count.ShouldBe(2);
    }

    [Fact]
    public async Task OnPaymentSucceededAsync_When_DeliveredTwice_Then_TransitionsOnceAndRepublishesSameCompleteOrder()
    {
        // Arrange
        var saga = CreateSaga(OrderStatus.StockReserved);
        var paymentSucceeded = new PaymentSucceededEvent(saga.Id);

        // Act
        await _orchestrator.OnPaymentSucceededAsync(paymentSucceeded);
        await _orchestrator.OnPaymentSucceededAsync(paymentSucceeded);

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.Completed]);
        AssertPublishedTwiceWithSameId<CompleteOrderCommand>(c => c.Id, saga.Id, SagaCommandId.CompleteOrder);
        _eventBusMock.Invocations.Count.ShouldBe(2);
    }

    [Fact]
    public async Task OnStockFailedAsync_When_DeliveredTwice_Then_TransitionsOnceAndRepublishesSameCancelOrder()
    {
        // Arrange
        var saga = CreateSaga(OrderStatus.OrderCreated);
        var stockFailed = new StockReservationFailedEvent(saga.Id, saga.OrderId!.Value, "Out of stock");

        // Act
        await _orchestrator.OnStockFailedAsync(stockFailed);
        await _orchestrator.OnStockFailedAsync(stockFailed);

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.StockReservedFailed]);
        AssertPublishedTwiceWithSameId<CancelOrderCommand>(c => c.Id, saga.Id, SagaCommandId.CancelOrder);
        _eventBusMock.Invocations.Count.ShouldBe(2);
    }

    [Fact]
    public async Task OnPaymentFailedAsync_When_DeliveredTwice_Then_TransitionsOnceAndRepublishesSameCompensation()
    {
        // Arrange
        var saga = CreateSaga(OrderStatus.StockReserved);
        var paymentFailed = new PaymentFailedEvent(saga.Id, "Card declined");

        // Act
        await _orchestrator.OnPaymentFailedAsync(paymentFailed);
        await _orchestrator.OnPaymentFailedAsync(paymentFailed);

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.PaymentFailed]);
        AssertPublishedTwiceWithSameId<ReleaseProductStockCommand>(c => c.Id, saga.Id, SagaCommandId.ReleaseStock);
        AssertPublishedTwiceWithSameId<CancelOrderCommand>(c => c.Id, saga.Id, SagaCommandId.CancelOrder);
        _eventBusMock.Invocations.Count.ShouldBe(4);
    }

    [Fact]
    public async Task OnPaymentSucceededAsync_When_SagaAlreadyCompleted_Then_RepublishesCompleteOrderWithoutSaving()
    {
        // Arrange
        var saga = CreateSaga(OrderStatus.Completed);

        // Act
        await _orchestrator.OnPaymentSucceededAsync(new PaymentSucceededEvent(saga.Id));

        // Assert
        _sagaRepositoryMock.Verify(r => r.SaveAsync(It.IsAny<CheckoutSagaState>()), Times.Never);
        saga.StatusId.ShouldBe(OrderStatus.Completed);
        Published<CompleteOrderCommand>().ShouldHaveSingleItem()
            .Id.ShouldBe(SagaCommandId.For(saga.Id, SagaCommandId.CompleteOrder));
    }

    [Fact]
    public async Task OnPaymentFailedAsync_When_PublishFailsAfterSaveThenEventRedelivered_Then_RepublishesCompensationWithSameIds()
    {
        // Arrange: PaymentFailed is saved, then the release-stock publish fails and the message is dead-lettered.
        var saga = CreateSaga(OrderStatus.StockReserved);
        var paymentFailed = new PaymentFailedEvent(saga.Id, "Card declined");
        _eventBusMock.SetupSequence(b => b.PublishAsync(It.IsAny<ReleaseProductStockCommand>()))
            .ThrowsAsync(new InvalidOperationException("Broker unavailable"))
            .Returns(Task.CompletedTask);

        // Act
        await Should.ThrowAsync<InvalidOperationException>(() => _orchestrator.OnPaymentFailedAsync(paymentFailed));
        await _orchestrator.OnPaymentFailedAsync(paymentFailed);

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.PaymentFailed]);
        AssertPublishedTwiceWithSameId<ReleaseProductStockCommand>(c => c.Id, saga.Id, SagaCommandId.ReleaseStock);
        Published<CancelOrderCommand>().ShouldHaveSingleItem()
            .Id.ShouldBe(SagaCommandId.For(saga.Id, SagaCommandId.CancelOrder));
    }

    [Fact]
    public async Task OnStockFailedAsync_When_PublishFailsAfterSaveThenEventRedelivered_Then_RepublishesCancelOrderWithSameId()
    {
        // Arrange
        var saga = CreateSaga(OrderStatus.OrderCreated);
        var stockFailed = new StockReservationFailedEvent(saga.Id, saga.OrderId!.Value, "Out of stock");
        _eventBusMock.SetupSequence(b => b.PublishAsync(It.IsAny<CancelOrderCommand>()))
            .ThrowsAsync(new InvalidOperationException("Broker unavailable"))
            .Returns(Task.CompletedTask);

        // Act
        await Should.ThrowAsync<InvalidOperationException>(() => _orchestrator.OnStockFailedAsync(stockFailed));
        await _orchestrator.OnStockFailedAsync(stockFailed);

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.StockReservedFailed]);
        AssertPublishedTwiceWithSameId<CancelOrderCommand>(c => c.Id, saga.Id, SagaCommandId.CancelOrder);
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
        await _orchestrator.OnOrderCreatedAsync(new OrderCreatedEvent(saga.Id, Guid.NewGuid()));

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
        await _orchestrator.OnStockReservedAsync(new StockReservedEvent(saga.Id, saga.OrderId!.Value));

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
        await _orchestrator.OnStockFailedAsync(new StockReservationFailedEvent(saga.Id, saga.OrderId!.Value, "Out of stock"));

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
        await _orchestrator.OnPaymentSucceededAsync(new PaymentSucceededEvent(saga.Id));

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
        await _orchestrator.OnPaymentFailedAsync(new PaymentFailedEvent(saga.Id, "Card declined"));

        // Assert
        AssertNoSideEffects(saga, status);
    }

    [Fact]
    public async Task OnPaymentSucceededAsync_When_ConcurrentDeliveryWinsTheSave_Then_RepublishesWithoutSecondTransition()
    {
        // Arrange: the first read is stale; after the conflict the reload shows the other delivery's transition.
        var stale = CreateSaga(OrderStatus.StockReserved);
        var current = CopyOf(stale, OrderStatus.Completed);
        _sagaRepositoryMock.SetupSequence(r => r.GetAsync(stale.Id))
            .ReturnsAsync(stale)
            .ReturnsAsync(current);
        _sagaRepositoryMock.Setup(r => r.SaveAsync(stale)).ThrowsAsync(new DbUpdateConcurrencyException());

        // Act
        await _orchestrator.OnPaymentSucceededAsync(new PaymentSucceededEvent(stale.Id));

        // Assert
        _sagaRepositoryMock.Verify(r => r.GetAsync(stale.Id), Times.Exactly(2));
        _savedStatuses.ShouldBeEmpty();
        Published<CompleteOrderCommand>().ShouldHaveSingleItem()
            .Id.ShouldBe(SagaCommandId.For(stale.Id, SagaCommandId.CompleteOrder));
    }

    [Fact]
    public async Task OnStockReservedAsync_When_ConcurrentStockFailureWinsTheSave_Then_RechecksAndDoesNothing()
    {
        // Arrange
        var stale = CreateSaga(OrderStatus.OrderCreated);
        var current = CopyOf(stale, OrderStatus.StockReservedFailed);
        _sagaRepositoryMock.SetupSequence(r => r.GetAsync(stale.Id))
            .ReturnsAsync(stale)
            .ReturnsAsync(current);
        _sagaRepositoryMock.Setup(r => r.SaveAsync(stale)).ThrowsAsync(new DbUpdateConcurrencyException());

        // Act
        await _orchestrator.OnStockReservedAsync(new StockReservedEvent(stale.Id, stale.OrderId!.Value));

        // Assert
        _sagaRepositoryMock.Verify(r => r.GetAsync(stale.Id), Times.Exactly(2));
        _eventBusMock.Invocations.ShouldBeEmpty();
    }

    [Fact]
    public async Task OnOrderCreatedAsync_When_SaveConflictsOnce_Then_RetriesAndReservesStockOnce()
    {
        // Arrange: an unrelated update moved xmin on; the reload still shows Started.
        var stale = CreateSaga(OrderStatus.Started);
        var current = CopyOf(stale, OrderStatus.Started);
        _sagaRepositoryMock.SetupSequence(r => r.GetAsync(stale.Id))
            .ReturnsAsync(stale)
            .ReturnsAsync(current);
        _sagaRepositoryMock.Setup(r => r.SaveAsync(stale)).ThrowsAsync(new DbUpdateConcurrencyException());

        // Act
        await _orchestrator.OnOrderCreatedAsync(new OrderCreatedEvent(stale.Id, Guid.NewGuid()));

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.OrderCreated]);
        Published<ReserveProductStockCommand>().ShouldHaveSingleItem().CorrelationId.ShouldBe(stale.Id);
    }

    [Fact]
    public async Task OnStockReservedAsync_When_EverySaveConflicts_Then_ThrowsAfterMaxAttemptsWithoutPublishing()
    {
        // Arrange
        var saga = CreateSaga(OrderStatus.OrderCreated);
        _sagaRepositoryMock.Setup(r => r.GetAsync(saga.Id)).ReturnsAsync(() => CopyOf(saga, OrderStatus.OrderCreated));
        _sagaRepositoryMock.Setup(r => r.SaveAsync(It.IsAny<CheckoutSagaState>())).ThrowsAsync(new DbUpdateConcurrencyException());

        // Act
        var act = () => _orchestrator.OnStockReservedAsync(new StockReservedEvent(saga.Id, saga.OrderId!.Value));

        // Assert
        await act.ShouldThrowAsync<DbUpdateConcurrencyException>();
        _sagaRepositoryMock.Verify(r => r.GetAsync(saga.Id), Times.Exactly(CheckoutSagaOrchestrator.MaxTransitionAttempts));
        _eventBusMock.Invocations.ShouldBeEmpty();
    }

    private List<T> Published<T>() =>
        _eventBusMock.Invocations.Select(invocation => invocation.Arguments[0]).OfType<T>().ToList();

    private void AssertPublishedTwiceWithSameId<T>(Func<T, Guid> idOf, Guid correlationId, string step)
    {
        var expected = SagaCommandId.For(correlationId, step);
        Published<T>().Select(idOf).ShouldBe([expected, expected]);
    }

    private void AssertNoSideEffects(CheckoutSagaState saga, OrderStatus status)
    {
        saga.StatusId.ShouldBe(status);
        _sagaRepositoryMock.Verify(r => r.SaveAsync(It.IsAny<CheckoutSagaState>()), Times.Never);
        _eventBusMock.Invocations.ShouldBeEmpty();
    }

    private CheckoutSagaOrchestrator CreateOrchestrator(SagaDbContext dbContext) =>
        new(_eventBusMock.Object, new SagaRepository(dbContext), NullLogger<CheckoutSagaOrchestrator>.Instance);

    private static SagaDbContext CreateInMemoryDbContext() =>
        new(new DbContextOptionsBuilder<SagaDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options);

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
        CardNumber = "4111111111111111",
        CVV = "123",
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
            CardNumber = "4111111111111111",
            CVV = "123",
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

        _sagaRepositoryMock.Setup(r => r.GetAsync(saga.Id)).ReturnsAsync(saga);
        return saga;
    }
}
