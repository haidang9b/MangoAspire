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
    public async Task StartAsync_When_SameEventDeliveredTwice_Then_StartsOneSagaAndCreatesOneOrder()
    {
        // Arrange
        using var dbContext = CreateInMemoryDbContext();
        var orchestrator = CreateOrchestrator(dbContext);
        var checkedOut = CreateCheckedOutEvent(Guid.NewGuid());

        // Act
        await orchestrator.StartAsync(checkedOut);
        await orchestrator.StartAsync(checkedOut);

        // Assert
        var saga = (await dbContext.CheckoutSagaStates.ToListAsync()).ShouldHaveSingleItem();
        saga.SourceEventId.ShouldBe(checkedOut.Id);
        Published<CreateOrderCommand>().ShouldHaveSingleItem().CorrelationId.ShouldBe(saga.Id);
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
    public async Task OnOrderCreatedAsync_When_DeliveredTwice_Then_ReservesStockOnce()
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
        Published<ReserveProductStockCommand>().ShouldHaveSingleItem()
            .Id.ShouldBe(SagaCommandId.For(saga.Id, SagaCommandId.ReserveStock));
        _eventBusMock.Invocations.Count.ShouldBe(1);
    }

    [Fact]
    public async Task OnStockReservedAsync_When_DeliveredTwice_Then_ProcessesPaymentOnce()
    {
        // Arrange
        var saga = CreateSaga(OrderStatus.OrderCreated);
        var stockReserved = new StockReservedEvent(saga.Id, saga.OrderId!.Value);

        // Act
        await _orchestrator.OnStockReservedAsync(stockReserved);
        await _orchestrator.OnStockReservedAsync(stockReserved);

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.StockReserved]);
        Published<CreatePaymentCommand>().ShouldHaveSingleItem()
            .Id.ShouldBe(SagaCommandId.For(saga.Id, SagaCommandId.CreatePayment));
        _eventBusMock.Invocations.Count.ShouldBe(1);
    }

    [Fact]
    public async Task OnPaymentSucceededAsync_When_DeliveredTwice_Then_CompletesOrderOnce()
    {
        // Arrange
        var saga = CreateSaga(OrderStatus.StockReserved);
        var paymentSucceeded = new PaymentSucceededEvent(saga.Id);

        // Act
        await _orchestrator.OnPaymentSucceededAsync(paymentSucceeded);
        await _orchestrator.OnPaymentSucceededAsync(paymentSucceeded);

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.Completed]);
        Published<CompleteOrderCommand>().ShouldHaveSingleItem()
            .Id.ShouldBe(SagaCommandId.For(saga.Id, SagaCommandId.CompleteOrder));
        _eventBusMock.Invocations.Count.ShouldBe(1);
    }

    [Fact]
    public async Task OnStockFailedAsync_When_DeliveredTwice_Then_CancelsOrderOnce()
    {
        // Arrange
        var saga = CreateSaga(OrderStatus.OrderCreated);
        var stockFailed = new StockReservationFailedEvent(saga.Id, saga.OrderId!.Value, "Out of stock");

        // Act
        await _orchestrator.OnStockFailedAsync(stockFailed);
        await _orchestrator.OnStockFailedAsync(stockFailed);

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.StockReservedFailed]);
        Published<CancelOrderCommand>().ShouldHaveSingleItem()
            .Id.ShouldBe(SagaCommandId.For(saga.Id, SagaCommandId.CancelOrder));
        _eventBusMock.Invocations.Count.ShouldBe(1);
    }

    [Fact]
    public async Task OnPaymentFailedAsync_When_DeliveredTwice_Then_ReleasesStockAndCancelsOrderOnce()
    {
        // Arrange
        var saga = CreateSaga(OrderStatus.StockReserved);
        var paymentFailed = new PaymentFailedEvent(saga.Id, "Card declined");

        // Act
        await _orchestrator.OnPaymentFailedAsync(paymentFailed);
        await _orchestrator.OnPaymentFailedAsync(paymentFailed);

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.PaymentFailed]);
        Published<ReleaseProductStockCommand>().ShouldHaveSingleItem()
            .Id.ShouldBe(SagaCommandId.For(saga.Id, SagaCommandId.ReleaseStock));
        Published<CancelOrderCommand>().ShouldHaveSingleItem()
            .Id.ShouldBe(SagaCommandId.For(saga.Id, SagaCommandId.CancelOrder));
        _eventBusMock.Invocations.Count.ShouldBe(2);
    }

    [Theory]
    [InlineData(OrderStatus.OrderCreated)]
    [InlineData(OrderStatus.Completed)]
    [InlineData(OrderStatus.PaymentFailed)]
    public async Task OnOrderCreatedAsync_When_SagaIsNotStarted_Then_DoesNothing(OrderStatus status)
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
    [InlineData(OrderStatus.StockReserved)]
    [InlineData(OrderStatus.StockReservedFailed)]
    public async Task OnStockReservedAsync_When_SagaIsNotOrderCreated_Then_DoesNothing(OrderStatus status)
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
    public async Task OnStockFailedAsync_When_SagaIsNotOrderCreated_Then_DoesNothing(OrderStatus status)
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
    [InlineData(OrderStatus.PaymentFailed)]
    [InlineData(OrderStatus.Completed)]
    public async Task OnPaymentSucceededAsync_When_SagaIsNotStockReserved_Then_DoesNothing(OrderStatus status)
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
    [InlineData(OrderStatus.Completed)]
    [InlineData(OrderStatus.PaymentFailed)]
    public async Task OnPaymentFailedAsync_When_SagaIsNotStockReserved_Then_DoesNothing(OrderStatus status)
    {
        // Arrange
        var saga = CreateSaga(status);

        // Act
        await _orchestrator.OnPaymentFailedAsync(new PaymentFailedEvent(saga.Id, "Card declined"));

        // Assert
        AssertNoSideEffects(saga, status);
    }

    [Fact]
    public async Task OnPaymentSucceededAsync_When_ConcurrentDeliveryWinsTheSave_Then_RechecksAndDoesNothing()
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
