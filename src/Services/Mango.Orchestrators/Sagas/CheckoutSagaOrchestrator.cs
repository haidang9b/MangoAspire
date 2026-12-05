using Mango.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace Mango.Orchestrators.Sagas;

/// <summary>
/// Orchestrates the Checkout Saga workflow.
/// Coordinates order creation, stock reservation, and payment processing.
/// </summary>
/// <remarks>
/// Every step enqueues its commands <b>before</b> the repository saves the saga
/// (<see cref="ISagaRepository.TryStartAsync"/> or <see cref="ISagaRepository.SaveAsync"/>): the
/// outbox and the repository share the scoped <c>SagaDbContext</c>, so the saga state and the
/// commands are written by one <c>SaveChangesAsync</c> and commit together. The outbox relay
/// publishes the commands after commit. A replayed event therefore has nothing left to send: its
/// step's commands were committed with the status it finds.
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

    /// <summary>How many times a transition is re-checked after losing a concurrent update.</summary>
    internal const int MaxTransitionAttempts = 3;

    internal const string MissingPaymentTokenReason = "Saga started before SEC-PCI-001: no payment token";

    #region Saga Entry Point

    public async Task StartAsync(CartCheckedOutEvent @event)
    {
        logger.LogInformation("Starting checkout saga for Cart: {CartId}, User: {UserId}",
            @event.CartId, @event.UserId);

        var existing = await sagaRepository.FindBySourceEventIdAsync(@event.Id);
        if (existing is not null)
        {
            // Its CreateOrderCommand was committed with it, so the outbox delivers it.
            logger.LogInformation("Saga {SagaId}: ignoring replayed CartCheckedOutEvent {EventId} in status {Status}",
                existing.Id, @event.Id, existing.StatusId);
            return;
        }

        var saga = new CheckoutSagaState
        {
            Id = Guid.NewGuid(),
            CartId = @event.CartId,
            SourceEventId = @event.Id,
            UserId = @event.UserId,
            StatusId = OrderStatus.Started,
            // The event carries a payment token, never the card, so this state holds no card data.
            ContextData = SerializeContext(@event),
        };

        await outbox.EnqueueAsync(new CreateOrderCommand(saga.Id, saga.CartId, @event)
        {
            Id = SagaCommandId.For(saga.Id, SagaCommandId.CreateOrder)
        });

        // A refused start discards the command enqueued above along with the saga.
        if (!await sagaRepository.TryStartAsync(saga))
        {
            logger.LogInformation(
                "Ignoring duplicate checkout for Cart: {CartId}, Event: {EventId}: a saga already exists for this event, or a running or completed one for this cart",
                @event.CartId, @event.Id);
            return;
        }

        logger.LogInformation("Saga {SagaId} created. Publishing CreateOrderCommand", saga.Id);
    }

    #endregion

    #region Happy Path Handlers

    public async Task OnOrderCreatedAsync(OrderCreatedEvent @event)
    {
        logger.LogInformation("Order created for Saga: {SagaId}, Order: {OrderId}",
            @event.CorrelationId, @event.OrderId);

        await TransitionAsync(@event.CorrelationId, nameof(OrderCreatedEvent),
            OrderStatus.Started, OrderStatus.OrderCreated,
            apply: saga => saga.OrderId = @event.OrderId,
            enqueueCommands: async saga =>
            {
                var context = DeserializeContext(saga.ContextData);
                var stockItems = context?.CartDetails.Select(cd => new ReserveProductStockCommand.StockItem
                {
                    ProductId = cd.ProductId,
                    Quantity = cd.Count
                }) ?? [];

                logger.LogInformation("Saga {SagaId}: Publishing ReserveProductStockCommand", saga.Id);
                await outbox.EnqueueAsync(new ReserveProductStockCommand
                {
                    Id = SagaCommandId.For(saga.Id, SagaCommandId.ReserveStock),
                    CorrelationId = saga.Id,
                    Items = stockItems
                });
            });
    }

    public async Task OnStockReservedAsync(StockReservedEvent @event)
    {
        logger.LogInformation("Stock reserved for Saga: {SagaId}", @event.CorrelationId);

        await TransitionAsync(@event.CorrelationId, nameof(StockReservedEvent), OrderStatus.OrderCreated,
            chooseStep: loaded =>
            {
                var context = DeserializeContext(loaded.ContextData);

                // Sagas started before SEC-PCI-001 stored no token: fail them through the
                // payment-failure compensation (release stock, cancel order) in this same transition,
                // rather than leave the stock reserved.
                if (context is not null && context.PaymentToken is not { Length: > 0 })
                {
                    return new SagaStep(OrderStatus.PaymentFailed, saga =>
                    {
                        // In the step, not the chooser, so a replay (which enqueues nothing) logs nothing.
                        logger.LogWarning("Saga {SagaId}: no payment token (started before SEC-PCI-001); compensating", saga.Id);
                        return EnqueuePaymentCompensationAsync(saga, MissingPaymentTokenReason);
                    });
                }

                return new SagaStep(OrderStatus.StockReserved, async saga =>
                {
                    if (context is not { PaymentToken: { } paymentToken })
                    {
                        throw new InvalidOperationException($"Saga {saga.Id}: Context data is null or invalid");
                    }

                    logger.LogInformation("Saga {SagaId}: Publishing CreatePaymentCommand for Order: {OrderId}",
                        saga.Id, saga.OrderId);

                    await outbox.EnqueueAsync(new CreatePaymentCommand(
                        saga.Id,
                        saga.OrderId.GetValueOrDefault(),
                        context.OrderTotal,
                        paymentToken,
                        context.CardLast4,
                        context.Email
                    )
                    {
                        Id = SagaCommandId.For(saga.Id, SagaCommandId.CreatePayment)
                    });
                });
            });
    }

    public async Task OnPaymentSucceededAsync(PaymentSucceededEvent @event)
    {
        logger.LogInformation("Payment succeeded for Saga: {SagaId}", @event.CorrelationId);

        var completed = await TransitionAsync(@event.CorrelationId, nameof(PaymentSucceededEvent),
            OrderStatus.StockReserved, OrderStatus.Completed,
            enqueueCommands: async saga =>
            {
                // Publish command to complete the order
                await outbox.EnqueueAsync(new CompleteOrderCommand(saga.Id, saga.OrderId.GetValueOrDefault())
                {
                    Id = SagaCommandId.For(saga.Id, SagaCommandId.CompleteOrder)
                });
            });

        if (completed)
        {
            logger.LogInformation("Saga {SagaId}: Completed successfully", @event.CorrelationId);
        }
    }

    #endregion

    #region Compensation Handlers

    public async Task OnStockFailedAsync(StockReservationFailedEvent @event)
    {
        logger.LogWarning("Stock reservation failed for Saga: {SagaId}, Reason: {Reason}",
            @event.CorrelationId, @event.Reason);

        await TransitionAsync(@event.CorrelationId, nameof(StockReservationFailedEvent),
            OrderStatus.OrderCreated, OrderStatus.StockReservedFailed,
            enqueueCommands: async saga =>
            {
                logger.LogInformation("Saga {SagaId}: Publishing CancelOrderCommand", saga.Id);
                await outbox.EnqueueAsync(new CancelOrderCommand(saga.Id, saga.OrderId.GetValueOrDefault(), @event.Reason)
                {
                    Id = SagaCommandId.For(saga.Id, SagaCommandId.CancelOrder)
                });
            });
    }

    public async Task OnPaymentFailedAsync(PaymentFailedEvent @event)
    {
        logger.LogWarning("Payment failed for Saga: {SagaId}, Reason: {Reason}",
            @event.CorrelationId, @event.Reason);

        var compensated = await TransitionAsync(@event.CorrelationId, nameof(PaymentFailedEvent),
            OrderStatus.StockReserved, OrderStatus.PaymentFailed,
            enqueueCommands: saga => EnqueuePaymentCompensationAsync(saga, @event.Reason));

        if (compensated)
        {
            logger.LogInformation("Saga {SagaId}: Failed - compensation completed", @event.CorrelationId);
        }
    }

    /// <summary>Enqueues the payment-failure compensation: release the stock, cancel the order.</summary>
    private async Task EnqueuePaymentCompensationAsync(CheckoutSagaState saga, string reason)
    {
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
            Id = SagaCommandId.For(saga.Id, SagaCommandId.ReleaseStock),
            CorrelationId = saga.Id,
            Items = stockItems
        });

        // Compensate: Cancel order
        logger.LogInformation("Saga {SagaId}: Publishing CancelOrderCommand", saga.Id);
        await outbox.EnqueueAsync(new CancelOrderCommand(saga.Id, saga.OrderId.GetValueOrDefault(), reason)
        {
            Id = SagaCommandId.For(saga.Id, SagaCommandId.CancelOrder)
        });
    }

    #endregion

    #region Private Helpers

    /// <summary>
    /// Moves the saga from <paramref name="expected"/> to <paramref name="next"/>: enqueues the step's
    /// commands, then saves, so the new status and the commands commit together. Returns
    /// <c>false</c>, having changed nothing, for a saga already in <paramref name="next"/> (a replay:
    /// its commands were committed with that status) or in any other status (a stale or out-of-order
    /// event). A concurrent update makes it reload and check again; the failed save has discarded that
    /// attempt's commands, so a retried transition enqueues them again.
    /// </summary>
    private Task<bool> TransitionAsync(
        Guid correlationId,
        string trigger,
        OrderStatus expected,
        OrderStatus next,
        Func<CheckoutSagaState, Task> enqueueCommands,
        Action<CheckoutSagaState>? apply = null)
        => TransitionAsync(correlationId, trigger, expected, _ => new SagaStep(next, enqueueCommands), apply);

    /// <summary>
    /// As above, for a step whose result depends on the saga: <paramref name="chooseStep"/> picks the
    /// target status and its commands from the saga loaded on each attempt.
    /// </summary>
    private async Task<bool> TransitionAsync(
        Guid correlationId,
        string trigger,
        OrderStatus expected,
        Func<CheckoutSagaState, SagaStep> chooseStep,
        Action<CheckoutSagaState>? apply = null)
    {
        for (var attempt = 1; ; attempt++)
        {
            var saga = await GetSagaAsync(correlationId);
            var (next, enqueueCommands) = chooseStep(saga);
            if (saga.StatusId == next)
            {
                logger.LogInformation("Saga {SagaId}: ignoring replayed {Trigger}; already in {Status}, its commands are in the outbox",
                    saga.Id, trigger, saga.StatusId);
                return false;
            }

            if (saga.StatusId != expected)
            {
                logger.LogInformation("Saga {SagaId}: ignoring {Trigger} in status {Status}; it expects {Expected}",
                    saga.Id, trigger, saga.StatusId, expected);
                return false;
            }

            saga.StatusId = next;
            apply?.Invoke(saga);
            await enqueueCommands(saga);

            try
            {
                await sagaRepository.SaveAsync(saga);
                return true;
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

    /// <summary>A transition's target status and the commands it enqueues.</summary>
    private readonly record struct SagaStep(OrderStatus Next, Func<CheckoutSagaState, Task> EnqueueCommands);

    private static CartCheckedOutEvent? DeserializeContext(string data)
        => JsonSerializer.Deserialize<CartCheckedOutEvent>(data, JsonOptions);

    private static string SerializeContext(CartCheckedOutEvent @event)
        => JsonSerializer.Serialize(@event, JsonOptions);

    #endregion
}
