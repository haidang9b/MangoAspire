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
        _outboxMock.Verify(o => o.EnqueueAsync(It.Is<CreatePaymentCommand>(c =>
            c.CorrelationId == saga.Id &&
            c.OrderId == saga.OrderId &&
            c.OrderTotal == 42.50m &&
            c.PaymentToken == PaymentToken &&
            c.CardLast4 == "1111" &&
            c.Email == "user@example.com"), It.IsAny<CancellationToken>()), Times.Once);
        _calls.ShouldBe(["enqueue CreatePaymentCommand", "save"]);
    }

    [Fact]
    public async Task StartAsync_When_PreTokenMessageArrives_Then_StartsSagaAndStoresNoCardData()
    {
        // Arrange - a CartCheckedOutEvent queued before SEC-PCI-001, read as the event bus reads it.
        CheckoutSagaState? saved = null;
        _sagaRepositoryMock
            .Setup(r => r.SaveAsync(It.IsAny<CheckoutSagaState>()))
            .Callback<CheckoutSagaState>(saga => saved = saga)
            .Returns(Task.CompletedTask);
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
        await _orchestrator.StartAsync(oldShape!);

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
        await _orchestrator.OnOrderCreatedAsync(new OrderCreatedEvent(saga.Id, saga.OrderId!.Value));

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
        await _orchestrator.OnStockReservedAsync(new StockReservedEvent(saga.Id, saga.OrderId!.Value));

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.PaymentFailed]);
        _calls.ShouldBe(["enqueue ReleaseProductStockCommand", "enqueue CancelOrderCommand", "save"]);
        _outboxMock.Verify(o => o.EnqueueAsync(It.IsAny<CreatePaymentCommand>(), It.IsAny<CancellationToken>()), Times.Never);
        _outboxMock.Verify(o => o.EnqueueAsync(It.Is<ReleaseProductStockCommand>(c =>
            c.CorrelationId == saga.Id && c.Items.Single().ProductId == productId && c.Items.Single().Quantity == 2), It.IsAny<CancellationToken>()), Times.Once);
        _outboxMock.Verify(o => o.EnqueueAsync(It.Is<CancelOrderCommand>(c =>
            c.CorrelationId == saga.Id && c.OrderId == saga.OrderId &&
            c.Reason == CheckoutSagaOrchestrator.MissingPaymentTokenReason), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task OnPaymentFailedAsync_When_ContextPredatesPaymentToken_Then_ReleasesStockAndCancelsOrder()
    {
        // Arrange - e.g. Payments declined a pre-change CreatePaymentCommand that had no token.
        var (saga, productId) = CreatePreTokenSaga(OrderStatus.StockReserved);

        // Act
        await _orchestrator.OnPaymentFailedAsync(new PaymentFailedEvent(saga.Id, "Payment declined: no payment token"));

        // Assert
        _savedStatuses.ShouldBe([OrderStatus.PaymentFailed]);
        _outboxMock.Verify(o => o.EnqueueAsync(It.Is<ReleaseProductStockCommand>(c =>
            c.CorrelationId == saga.Id && c.Items.Single().ProductId == productId), It.IsAny<CancellationToken>()), Times.Once);
        _outboxMock.Verify(o => o.EnqueueAsync(It.Is<CancelOrderCommand>(c =>
            c.CorrelationId == saga.Id && c.OrderId == saga.OrderId), It.IsAny<CancellationToken>()), Times.Once);
    }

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

        _sagaRepositoryMock.Setup(r => r.GetAsync(saga.Id)).ReturnsAsync(saga);
        return (saga, productId);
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
