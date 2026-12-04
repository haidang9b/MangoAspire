using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace Mango.Orchestrators.Sagas;

/// <summary>
/// Orchestrates the Checkout Saga workflow.
/// Coordinates order creation, stock reservation, and payment processing.
/// </summary>
public class CheckoutSagaOrchestrator(
    IEventBus eventBus,
    ISagaRepository sagaRepository,
    ILogger<CheckoutSagaOrchestrator> logger
) : ICheckoutSagaOrchestrator
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    /// <summary>How many times a transition is re-checked after losing a concurrent update.</summary>
    internal const int MaxTransitionAttempts = 3;

    #region Saga Entry Point

    public async Task StartAsync(CartCheckedOutEvent @event)
    {
        logger.LogInformation("Starting checkout saga for Cart: {CartId}, User: {UserId}",
            @event.CartId, @event.UserId);

        var existing = await sagaRepository.FindBySourceEventIdAsync(@event.Id);
        if (existing is not null)
        {
            if (existing.StatusId != OrderStatus.Started)
            {
                logger.LogInformation("Saga {SagaId}: ignoring replayed CartCheckedOutEvent {EventId} in status {Status}",
                    existing.Id, @event.Id, existing.StatusId);
                return;
            }

            // The earlier delivery may have saved the saga and then failed to publish.
            logger.LogInformation("Saga {SagaId}: CartCheckedOutEvent {EventId} replayed. Re-publishing CreateOrderCommand",
                existing.Id, @event.Id);
            await PublishCreateOrderAsync(existing, @event);
            return;
        }

        var saga = new CheckoutSagaState
        {
            Id = Guid.NewGuid(),
            CartId = @event.CartId,
            SourceEventId = @event.Id,
            UserId = @event.UserId,
            StatusId = OrderStatus.Started,
            ContextData = SerializeContext(@event),
        };

        if (!await sagaRepository.TryStartAsync(saga))
        {
            logger.LogInformation(
                "Ignoring duplicate checkout for Cart: {CartId}, Event: {EventId}: a saga already exists for this event, or a running or completed one for this cart",
                @event.CartId, @event.Id);
            return;
        }

        logger.LogInformation("Saga {SagaId} created. Publishing CreateOrderCommand", saga.Id);
        await PublishCreateOrderAsync(saga, @event);
    }

    private Task PublishCreateOrderAsync(CheckoutSagaState saga, CartCheckedOutEvent @event)
        => eventBus.PublishAsync(new CreateOrderCommand(saga.Id, saga.CartId, @event)
        {
            Id = SagaCommandId.For(saga.Id, SagaCommandId.CreateOrder)
        });

    #endregion

    #region Happy Path Handlers

    public async Task OnOrderCreatedAsync(OrderCreatedEvent @event)
    {
        logger.LogInformation("Order created for Saga: {SagaId}, Order: {OrderId}",
            @event.CorrelationId, @event.OrderId);

        var saga = await TransitionAsync(@event.CorrelationId, nameof(OrderCreatedEvent),
            OrderStatus.Started, OrderStatus.OrderCreated, s => s.OrderId = @event.OrderId);
        if (saga is null)
        {
            return;
        }

        var context = DeserializeContext(saga.ContextData);
        var stockItems = context?.CartDetails.Select(cd => new ReserveProductStockCommand.StockItem
        {
            ProductId = cd.ProductId,
            Quantity = cd.Count
        }) ?? [];

        logger.LogInformation("Saga {SagaId}: Publishing ReserveProductStockCommand", saga.Id);
        await eventBus.PublishAsync(new ReserveProductStockCommand
        {
            Id = SagaCommandId.For(saga.Id, SagaCommandId.ReserveStock),
            CorrelationId = saga.Id,
            Items = stockItems
        });
    }

    public async Task OnStockReservedAsync(StockReservedEvent @event)
    {
        logger.LogInformation("Stock reserved for Saga: {SagaId}", @event.CorrelationId);

        var saga = await TransitionAsync(@event.CorrelationId, nameof(StockReservedEvent),
            OrderStatus.OrderCreated, OrderStatus.StockReserved);
        if (saga is null)
        {
            return;
        }

        var context = DeserializeContext(saga.ContextData)
            ?? throw new InvalidOperationException($"Saga {saga.Id}: Context data is null or invalid");

        logger.LogInformation("Saga {SagaId}: Publishing CreatePaymentCommand for Order: {OrderId}",
            saga.Id, saga.OrderId);

        await eventBus.PublishAsync(new CreatePaymentCommand(
            saga.Id,
            saga.OrderId.GetValueOrDefault(),
            context.OrderTotal,
            context.CardNumber,
            context.CVV,
            context.ExpiryMonthYear ?? "",
            context.Email
        )
        {
            Id = SagaCommandId.For(saga.Id, SagaCommandId.CreatePayment)
        });
    }

    public async Task OnPaymentSucceededAsync(PaymentSucceededEvent @event)
    {
        logger.LogInformation("Payment succeeded for Saga: {SagaId}", @event.CorrelationId);

        var saga = await TransitionAsync(@event.CorrelationId, nameof(PaymentSucceededEvent),
            OrderStatus.StockReserved, OrderStatus.Completed);
        if (saga is null)
        {
            return;
        }

        // Publish command to complete the order
        await eventBus.PublishAsync(new CompleteOrderCommand(saga.Id, saga.OrderId.GetValueOrDefault())
        {
            Id = SagaCommandId.For(saga.Id, SagaCommandId.CompleteOrder)
        });

        logger.LogInformation("Saga {SagaId}: Completed successfully", saga.Id);
    }

    #endregion

    #region Compensation Handlers

    public async Task OnStockFailedAsync(StockReservationFailedEvent @event)
    {
        logger.LogWarning("Stock reservation failed for Saga: {SagaId}, Reason: {Reason}",
            @event.CorrelationId, @event.Reason);

        var saga = await TransitionAsync(@event.CorrelationId, nameof(StockReservationFailedEvent),
            OrderStatus.OrderCreated, OrderStatus.StockReservedFailed);
        if (saga is null)
        {
            return;
        }

        logger.LogInformation("Saga {SagaId}: Publishing CancelOrderCommand", saga.Id);
        await eventBus.PublishAsync(new CancelOrderCommand(saga.Id, saga.OrderId.GetValueOrDefault(), @event.Reason)
        {
            Id = SagaCommandId.For(saga.Id, SagaCommandId.CancelOrder)
        });
    }

    public async Task OnPaymentFailedAsync(PaymentFailedEvent @event)
    {
        logger.LogWarning("Payment failed for Saga: {SagaId}, Reason: {Reason}",
            @event.CorrelationId, @event.Reason);

        // Saved before compensating. A redelivered PaymentFailedEvent finds PaymentFailed and
        // re-publishes the same two commands, so a compensation lost to a failed publish is redone.
        var saga = await TransitionAsync(@event.CorrelationId, nameof(PaymentFailedEvent),
            OrderStatus.StockReserved, OrderStatus.PaymentFailed);
        if (saga is null)
        {
            return;
        }

        var context = DeserializeContext(saga.ContextData);

        // Compensate: Release reserved stock
        var stockItems = context?.CartDetails.Select(cd => new ReleaseProductStockCommand.StockItem
        {
            ProductId = cd.ProductId,
            Quantity = cd.Count
        }) ?? [];

        logger.LogInformation("Saga {SagaId}: Publishing ReleaseProductStockCommand", saga.Id);
        await eventBus.PublishAsync(new ReleaseProductStockCommand
        {
            Id = SagaCommandId.For(saga.Id, SagaCommandId.ReleaseStock),
            CorrelationId = saga.Id,
            Items = stockItems
        });

        // Compensate: Cancel order
        logger.LogInformation("Saga {SagaId}: Publishing CancelOrderCommand", saga.Id);
        await eventBus.PublishAsync(new CancelOrderCommand(saga.Id, saga.OrderId.GetValueOrDefault(), @event.Reason)
        {
            Id = SagaCommandId.For(saga.Id, SagaCommandId.CancelOrder)
        });

        logger.LogInformation("Saga {SagaId}: Failed - compensation completed", saga.Id);
    }

    #endregion

    #region Private Helpers

    /// <summary>
    /// Moves the saga from <paramref name="expected"/> to <paramref name="next"/>, saves it and
    /// returns it, and the caller publishes the step's commands. A saga already in
    /// <paramref name="next"/> is a replay (a redelivery, or a retry after the publish failed): it is
    /// returned unchanged, so the caller publishes the same commands again with the same ids, which
    /// the consumers de-duplicate. Any other status returns null, having changed nothing: the event
    /// is stale or out of order. A concurrent update makes it reload and check again.
    /// </summary>
    private async Task<CheckoutSagaState?> TransitionAsync(
        Guid correlationId,
        string trigger,
        OrderStatus expected,
        OrderStatus next,
        Action<CheckoutSagaState>? apply = null)
    {
        for (var attempt = 1; ; attempt++)
        {
            var saga = await GetSagaAsync(correlationId);
            if (saga.StatusId == next)
            {
                logger.LogInformation("Saga {SagaId}: {Trigger} replayed in status {Status}. Re-publishing the step's commands",
                    saga.Id, trigger, saga.StatusId);
                return saga;
            }

            if (saga.StatusId != expected)
            {
                logger.LogInformation("Saga {SagaId}: ignoring {Trigger} in status {Status}; it expects {Expected}",
                    saga.Id, trigger, saga.StatusId, expected);
                return null;
            }

            saga.StatusId = next;
            apply?.Invoke(saga);

            try
            {
                await sagaRepository.SaveAsync(saga);
                return saga;
            }
            catch (DbUpdateConcurrencyException) when (attempt < MaxTransitionAttempts)
            {
                logger.LogInformation("Saga {SagaId}: concurrent update while handling {Trigger}; checking again (attempt {Attempt} of {MaxAttempts})",
                    saga.Id, trigger, attempt + 1, MaxTransitionAttempts);
            }
        }
    }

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
