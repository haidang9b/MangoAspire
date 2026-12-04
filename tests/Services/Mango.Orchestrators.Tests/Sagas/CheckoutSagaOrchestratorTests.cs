using EventBus.Events;
using Mango.Infrastructure.Outbox;
using System.Text.Json;

namespace Mango.Orchestrators.Tests.Sagas;

public class CheckoutSagaOrchestratorTests
{
    private readonly Mock<IOutbox> _outboxMock = new();
    private readonly Mock<ISagaRepository> _sagaRepositoryMock = new();
    private readonly List<OrderStatus> _savedStatuses = [];
    private readonly List<string> _calls = [];
    private readonly CheckoutSagaOrchestrator _orchestrator;

    public CheckoutSagaOrchestratorTests()
    {
        // The orchestrator mutates the saga instance it loaded, so record the status at save time.
        _sagaRepositoryMock
            .Setup(r => r.SaveAsync(It.IsAny<CheckoutSagaState>()))
            .Callback<CheckoutSagaState>(saga =>
            {
                _savedStatuses.Add(saga.StatusId);
                _calls.Add("save");
            })
            .Returns(Task.CompletedTask);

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
        // before SaveAsync commits in the same SaveChangesAsync as the saga state.
        var checkedOut = JsonSerializer.Deserialize<CartCheckedOutEvent>(CreateSaga(OrderStatus.Started).ContextData)!;

        // Act
        await _orchestrator.StartAsync(checkedOut);

        // Assert
        _calls.ShouldBe(["enqueue CreateOrderCommand", "save"]);
        _savedStatuses.ShouldBe([OrderStatus.Started]);
    }

    [Fact]
    public async Task OnOrderCreatedAsync_When_OrderCreated_Then_EnqueuesReserveStockBeforeSavingSaga()
    {
        // Arrange
        var saga = CreateSaga(OrderStatus.Started);

        // Act
        await _orchestrator.OnOrderCreatedAsync(new OrderCreatedEvent(saga.Id, saga.OrderId!.Value));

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
        await _orchestrator.OnStockFailedAsync(new StockReservationFailedEvent(saga.Id, saga.OrderId!.Value, "Out of stock"));

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.StockReservedFailed]);
        _outboxMock.Verify(o => o.EnqueueAsync(It.Is<CancelOrderCommand>(c =>
            c.CorrelationId == saga.Id && c.OrderId == saga.OrderId), It.IsAny<CancellationToken>()), Times.Once);
        _calls.ShouldBe(["enqueue CancelOrderCommand", "save"]);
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
        _outboxMock.Verify(o => o.EnqueueAsync(It.Is<ReleaseProductStockCommand>(c =>
            c.CorrelationId == saga.Id), It.IsAny<CancellationToken>()), Times.Once);
        _outboxMock.Verify(o => o.EnqueueAsync(It.Is<CancelOrderCommand>(c =>
            c.CorrelationId == saga.Id && c.OrderId == saga.OrderId), It.IsAny<CancellationToken>()), Times.Once);
        _calls.ShouldBe(["enqueue ReleaseProductStockCommand", "enqueue CancelOrderCommand", "save"]);
    }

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
