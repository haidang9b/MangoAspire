using System.Text.Json;

namespace Mango.Orchestrators.Tests.Sagas;

public class CheckoutSagaOrchestratorTests
{
    private const string PaymentToken = "tok_0123456789abcdef0123456789abcdef";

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
    public async Task StartAsync_When_CartCheckedOut_Then_StoresContextWithTokenAndNoCardData()
    {
        // Arrange
        CheckoutSagaState? saved = null;
        _sagaRepositoryMock
            .Setup(r => r.SaveAsync(It.IsAny<CheckoutSagaState>()))
            .Callback<CheckoutSagaState>(saga => saved = saga)
            .Returns(Task.CompletedTask);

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
        await _orchestrator.StartAsync(checkedOut);

        // Assert
        saved.ShouldNotBeNull();
        saved.ContextData.ShouldContain(PaymentToken);
        saved.ContextData.ShouldNotContain("CardNumber", Case.Insensitive);
        saved.ContextData.ShouldNotContain("CVV", Case.Insensitive);
        saved.ContextData.ShouldNotContain("ExpiryMonthYear", Case.Insensitive);
    }

    [Fact]
    public async Task OnStockReservedAsync_When_StockReserved_Then_PublishesPaymentCommandWithTokenAndLast4()
    {
        // Arrange
        var saga = CreateSaga(OrderStatus.OrderCreated);

        // Act
        await _orchestrator.OnStockReservedAsync(new StockReservedEvent(saga.Id, saga.OrderId!.Value));

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.StockReserved]);
        _eventBusMock.Verify(b => b.PublishAsync(It.Is<CreatePaymentCommand>(c =>
            c.CorrelationId == saga.Id &&
            c.OrderId == saga.OrderId &&
            c.OrderTotal == 42.50m &&
            c.PaymentToken == PaymentToken &&
            c.CardLast4 == "1111" &&
            c.Email == "user@example.com")), Times.Once);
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

        _sagaRepositoryMock.Setup(r => r.GetAsync(saga.Id)).ReturnsAsync(saga);
        return saga;
    }
}
