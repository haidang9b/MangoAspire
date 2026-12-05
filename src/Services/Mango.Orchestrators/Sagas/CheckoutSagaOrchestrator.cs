using Mango.Infrastructure.Outbox;
using System.Text.Json;

namespace Mango.Orchestrators.Sagas;

/// <summary>
/// Orchestrates the Checkout Saga workflow.
/// Coordinates order creation, stock reservation, and payment processing.
/// </summary>
/// <remarks>
/// Every step enqueues its commands <b>before</b> <see cref="ISagaRepository.SaveAsync"/>: the
/// outbox and the repository share the scoped <c>SagaDbContext</c>, so the saga state and the
/// commands are written by one <c>SaveChangesAsync</c> and commit together. The outbox relay
/// publishes the commands after commit.
/// </remarks>
public class CheckoutSagaOrchestrator(
    IOutbox outbox,
    ISagaRepository sagaRepository,
    ILogger<CheckoutSagaOrchestrator> logger
) : ICheckoutSagaOrchestrator
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    internal const string MissingPaymentTokenReason = "Saga started before SEC-PCI-001: no payment token";

    #region Saga Entry Point

    public async Task StartAsync(CartCheckedOutEvent @event)
    {
        logger.LogInformation("Starting checkout saga for Cart: {CartId}, User: {UserId}",
            @event.CartId, @event.UserId);

        var saga = new CheckoutSagaState
        {
            Id = Guid.NewGuid(),
            CartId = @event.CartId,
            UserId = @event.UserId,
            StatusId = OrderStatus.Started,
            // The event carries a payment token, never the card, so this state holds no card data.
            ContextData = SerializeContext(@event),
        };

        logger.LogInformation("Saga {SagaId} created. Publishing CreateOrderCommand", saga.Id);
        await outbox.EnqueueAsync(new CreateOrderCommand(saga.Id, saga.CartId, @event));

        await sagaRepository.SaveAsync(saga);
    }

    #endregion

    #region Happy Path Handlers

    public async Task OnOrderCreatedAsync(OrderCreatedEvent @event)
    {
        logger.LogInformation("Order created for Saga: {SagaId}, Order: {OrderId}",
            @event.CorrelationId, @event.OrderId);

        var saga = await GetSagaAsync(@event.CorrelationId);
        saga.StatusId = OrderStatus.OrderCreated;
        saga.OrderId = @event.OrderId;

        var context = DeserializeContext(saga.ContextData);
        var stockItems = context?.CartDetails.Select(cd => new ReserveProductStockCommand.StockItem
        {
            ProductId = cd.ProductId,
            Quantity = cd.Count
        }) ?? [];

        logger.LogInformation("Saga {SagaId}: Publishing ReserveProductStockCommand", saga.Id);
        await outbox.EnqueueAsync(new ReserveProductStockCommand
        {
            CorrelationId = saga.Id,
            Items = stockItems
        });

        await sagaRepository.SaveAsync(saga);
    }

    public async Task OnStockReservedAsync(StockReservedEvent @event)
    {
        logger.LogInformation("Stock reserved for Saga: {SagaId}", @event.CorrelationId);

        var saga = await GetSagaAsync(@event.CorrelationId);
        saga.StatusId = OrderStatus.StockReserved;

        var context = DeserializeContext(saga.ContextData)
            ?? throw new InvalidOperationException($"Saga {saga.Id}: Context data is null or invalid");

        // Sagas started before SEC-PCI-001 stored no token: fail them through the normal
        // compensation (release stock, cancel order) rather than leave the stock reserved.
        if (string.IsNullOrEmpty(context.PaymentToken))
        {
            await OnPaymentFailedAsync(new PaymentFailedEvent(saga.Id, MissingPaymentTokenReason));
            return;
        }

        logger.LogInformation("Saga {SagaId}: Publishing CreatePaymentCommand for Order: {OrderId}",
            saga.Id, saga.OrderId);

        await outbox.EnqueueAsync(new CreatePaymentCommand(
            saga.Id,
            saga.OrderId.GetValueOrDefault(),
            context.OrderTotal,
            context.PaymentToken,
            context.CardLast4,
            context.Email
        ));

        await sagaRepository.SaveAsync(saga);
    }

    public async Task OnPaymentSucceededAsync(PaymentSucceededEvent @event)
    {
        logger.LogInformation("Payment succeeded for Saga: {SagaId}", @event.CorrelationId);

        var saga = await GetSagaAsync(@event.CorrelationId);
        saga.StatusId = OrderStatus.Completed;

        // Publish command to complete the order
        await outbox.EnqueueAsync(new CompleteOrderCommand(saga.Id, saga.OrderId.GetValueOrDefault()));
        await sagaRepository.SaveAsync(saga);

        logger.LogInformation("Saga {SagaId}: Completed successfully", saga.Id);
    }

    #endregion

    #region Compensation Handlers

    public async Task OnStockFailedAsync(StockReservationFailedEvent @event)
    {
        logger.LogWarning("Stock reservation failed for Saga: {SagaId}, Reason: {Reason}",
            @event.CorrelationId, @event.Reason);

        var saga = await GetSagaAsync(@event.CorrelationId);
        saga.StatusId = OrderStatus.StockReservedFailed;

        logger.LogInformation("Saga {SagaId}: Publishing CancelOrderCommand", saga.Id);
        await outbox.EnqueueAsync(new CancelOrderCommand(saga.Id, saga.OrderId.GetValueOrDefault(), @event.Reason));

        await sagaRepository.SaveAsync(saga);
    }

    public async Task OnPaymentFailedAsync(PaymentFailedEvent @event)
    {
        logger.LogWarning("Payment failed for Saga: {SagaId}, Reason: {Reason}",
            @event.CorrelationId, @event.Reason);

        var saga = await GetSagaAsync(@event.CorrelationId);
        var context = DeserializeContext(saga.ContextData);

        // Compensate: Release reserved stock
        var stockItems = context?.CartDetails.Select(cd => new ReleaseProductStockCommand.StockItem
        {
            ProductId = cd.ProductId,
            Quantity = cd.Count
        }) ?? [];

        logger.LogInformation("Saga {SagaId}: Publishing ReleaseProductStockCommand", saga.Id);
        await outbox.EnqueueAsync(new ReleaseProductStockCommand
        {
            CorrelationId = saga.Id,
            Items = stockItems
        });

        // Compensate: Cancel order
        logger.LogInformation("Saga {SagaId}: Publishing CancelOrderCommand", saga.Id);
        await outbox.EnqueueAsync(new CancelOrderCommand(saga.Id, saga.OrderId.GetValueOrDefault(), @event.Reason));

        saga.StatusId = OrderStatus.PaymentFailed;
        await sagaRepository.SaveAsync(saga);

        logger.LogInformation("Saga {SagaId}: Failed - compensation completed", saga.Id);
    }

    #endregion

    #region Private Helpers

    private async Task<CheckoutSagaState> GetSagaAsync(Guid correlationId)
    {
        var saga = await sagaRepository.GetAsync(correlationId);
        if (saga == null)
        {
            logger.LogError("Saga not found: {CorrelationId}", correlationId);
            throw new InvalidOperationException($"Saga not found: {correlationId}");
        }
        return saga;
    }

    private static CartCheckedOutEvent? DeserializeContext(string data)
        => JsonSerializer.Deserialize<CartCheckedOutEvent>(data, JsonOptions);

    private static string SerializeContext(CartCheckedOutEvent @event)
        => JsonSerializer.Serialize(@event, JsonOptions);

    #endregion
}
