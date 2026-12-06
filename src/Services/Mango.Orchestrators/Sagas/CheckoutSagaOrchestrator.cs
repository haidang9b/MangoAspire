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

    internal const string LateOrderReason = "Order created after the checkout timed out";

    #region Saga Entry Point

    public async Task StartAsync(CartCheckedOutEvent @event, CancellationToken cancellationToken)
    {
        logger.LogInformation("Starting checkout saga for Cart: {CartId}, User: {UserId}",
            @event.CartId, @event.UserId);

        var existing = await sagaRepository.FindBySourceEventIdAsync(@event.Id, cancellationToken);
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
        }, cancellationToken);

        // A refused start discards the command enqueued above along with the saga.
        if (!await sagaRepository.TryStartAsync(saga, cancellationToken))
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

    public async Task OnOrderCreatedAsync(OrderCreatedEvent @event, CancellationToken cancellationToken)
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
                }, cancellationToken);
            },
            afterTimeout: async saga =>
            {
                // Timed out in Started: the order it never heard of exists after all. One that timed
                // out later already knew its order and cancelled it.
                if (saga.OrderId is not null)
                {
                    return false;
                }

                saga.OrderId = @event.OrderId;
                logger.LogWarning("Saga {SagaId}: order {OrderId} was created after the saga timed out; cancelling it",
                    saga.Id, @event.OrderId);
                await EnqueueCancelOrderAsync(saga, LateOrderReason, cancellationToken);
                return true;
            },
            cancellationToken: cancellationToken);
    }

    public async Task OnStockReservedAsync(StockReservedEvent @event, CancellationToken cancellationToken)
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
                        return EnqueuePaymentCompensationAsync(saga, MissingPaymentTokenReason, cancellationToken);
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
                    }, cancellationToken);
                });
            },
            afterTimeout: async saga =>
            {
                // A timeout in OrderCreated cancelled the order but could not know whether stock was
                // reserved; now it is, so give it back. Already in the outbox (the timeout in
                // StockReserved, or an earlier delivery): a replay changes nothing.
                if (await sagaRepository.FindCommandStateAsync(SagaCommandId.For(saga.Id, SagaCommandId.ReleaseStock), cancellationToken) is not null)
                {
                    return false;
                }

                logger.LogWarning("Saga {SagaId}: stock was reserved after the saga timed out; releasing it", saga.Id);
                await EnqueueReleaseStockAsync(saga, DeserializeContext(saga.ContextData), cancellationToken);
                return true;
            },
            cancellationToken: cancellationToken);
    }

    public async Task OnPaymentSucceededAsync(PaymentSucceededEvent @event, CancellationToken cancellationToken)
    {
        logger.LogInformation("Payment succeeded for Saga: {SagaId}", @event.CorrelationId);

        // Not Completed yet: that waits for Orders to confirm the order (OnOrderCompletedAsync).
        await TransitionAsync(@event.CorrelationId, nameof(PaymentSucceededEvent),
            OrderStatus.StockReserved, OrderStatus.CompletingOrder,
            enqueueCommands: async saga =>
            {
                // Publish command to complete the order
                await outbox.EnqueueAsync(new CompleteOrderCommand(saga.Id, saga.OrderId.GetValueOrDefault())
                {
                    Id = SagaCommandId.For(saga.Id, SagaCommandId.CompleteOrder)
                }, cancellationToken);
            },
            afterTimeout: saga =>
            {
                // The timeout released the stock and cancelled the order, yet the customer was charged.
                // Payments has no refund operation, so this needs a person.
                logger.LogError("Saga {SagaId}: payment succeeded after the saga timed out and order {OrderId} was cancelled; refund the customer by hand",
                    saga.Id, saga.OrderId);
                return Task.FromResult(false);
            },
            cancellationToken: cancellationToken);
    }

    public async Task OnOrderCompletedAsync(OrderCompletedEvent @event, CancellationToken cancellationToken)
    {
        logger.LogInformation("Order completed for Saga: {SagaId}, Order: {OrderId}",
            @event.CorrelationId, @event.OrderId);

        var completed = await TransitionAsync(@event.CorrelationId, nameof(OrderCompletedEvent),
            OrderStatus.CompletingOrder, OrderStatus.Completed,
            enqueueCommands: _ => Task.CompletedTask,
            cancellationToken: cancellationToken);

        if (completed)
        {
            logger.LogInformation("Saga {SagaId}: Completed successfully", @event.CorrelationId);
        }
    }

    #endregion

    #region Compensation Handlers

    public async Task OnStockFailedAsync(StockReservationFailedEvent @event, CancellationToken cancellationToken)
    {
        logger.LogWarning("Stock reservation failed for Saga: {SagaId}, Reason: {Reason}",
            @event.CorrelationId, @event.Reason);

        await TransitionAsync(@event.CorrelationId, nameof(StockReservationFailedEvent),
            OrderStatus.OrderCreated, OrderStatus.StockReservedFailed,
            enqueueCommands: async saga =>
            {
                await EnqueueCancelOrderAsync(saga, @event.Reason, cancellationToken);
                await EnqueueCheckoutFailedAsync(saga, DeserializeContext(saga.ContextData), @event.Reason, cancellationToken);
            },
            cancellationToken: cancellationToken);
    }

    public async Task OnPaymentFailedAsync(PaymentFailedEvent @event, CancellationToken cancellationToken)
    {
        logger.LogWarning("Payment failed for Saga: {SagaId}, Reason: {Reason}",
            @event.CorrelationId, @event.Reason);

        var compensated = await TransitionAsync(@event.CorrelationId, nameof(PaymentFailedEvent),
            OrderStatus.StockReserved, OrderStatus.PaymentFailed,
            enqueueCommands: saga => EnqueuePaymentCompensationAsync(saga, @event.Reason, cancellationToken),
            cancellationToken: cancellationToken);

        if (compensated)
        {
            logger.LogInformation("Saga {SagaId}: Failed - compensation completed", @event.CorrelationId);
        }
    }

    /// <summary>
    /// Enqueues the payment-failure compensation: release the stock, cancel the order, give the cart
    /// back.
    /// </summary>
    private async Task EnqueuePaymentCompensationAsync(CheckoutSagaState saga, string reason, CancellationToken cancellationToken)
    {
        var context = DeserializeContext(saga.ContextData);

        await EnqueueReleaseStockAsync(saga, context, cancellationToken);
        await EnqueueCancelOrderAsync(saga, reason, cancellationToken);
        await EnqueueCheckoutFailedAsync(saga, context, reason, cancellationToken);
    }

    private async Task EnqueueReleaseStockAsync(CheckoutSagaState saga, CartCheckedOutEvent? context, CancellationToken cancellationToken)
    {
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
        }, cancellationToken);
    }

    private async Task EnqueueCancelOrderAsync(CheckoutSagaState saga, string reason, CancellationToken cancellationToken)
    {
        logger.LogInformation("Saga {SagaId}: Publishing CancelOrderCommand", saga.Id);
        await outbox.EnqueueAsync(new CancelOrderCommand(saga.Id, saga.OrderId.GetValueOrDefault(), reason)
        {
            Id = SagaCommandId.For(saga.Id, SagaCommandId.CancelOrder)
        }, cancellationToken);
    }

    /// <summary>
    /// Enqueues <see cref="CheckoutFailedEvent"/>, so ShoppingCart restores the cart that checkout
    /// deleted. Every failure transition sends it, once per saga (deterministic id).
    /// </summary>
    private async Task EnqueueCheckoutFailedAsync(CheckoutSagaState saga, CartCheckedOutEvent? context, string reason, CancellationToken cancellationToken)
    {
        logger.LogInformation("Saga {SagaId}: Publishing CheckoutFailedEvent", saga.Id);
        await outbox.EnqueueAsync(new CheckoutFailedEvent
        {
            Id = SagaCommandId.For(saga.Id, SagaCommandId.CheckoutFailed),
            CorrelationId = saga.Id,
            CartId = saga.CartId,
            UserId = saga.UserId,
            CouponCode = context?.CouponCode,
            Items = context?.CartDetails
                .Select(cd => new CheckoutFailedEvent.CartItem { ProductId = cd.ProductId, Count = cd.Count })
                .ToList() ?? [],
            Reason = reason,
            CheckedOutAt = context is { CreationDate: var checkedOutAt } && checkedOutAt != default ? checkedOutAt : null
        }, cancellationToken);
    }

    #endregion

    #region Timeout

    public async Task<bool> TimeOutAsync(Guid sagaId, DateTime stuckSince, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            var saga = await GetSagaAsync(sagaId, cancellationToken);

            // Re-checked on every attempt: a reply, another instance's sweep or a lost race may have
            // moved the saga on since the sweep read it. Statuses never repeat, so a saga still in its
            // status and not updated since the cut-off is still stuck.
            if (!CheckoutSagaState.TimeoutStatuses.Contains(saga.StatusId) || saga.UpdatedDate >= stuckSince)
            {
                logger.LogInformation("Saga {SagaId}: no longer stuck (status {Status}); timeout skipped", saga.Id, saga.StatusId);
                return false;
            }

            var stuckIn = saga.StatusId;
            var awaitedCommand = UnsentCommand.AlreadySent;
            if (stuckIn != OrderStatus.CompletingOrder)
            {
                // The command the saga waits on. If it is not confirmed published (a broker outage, a
                // row that ended Failed), delete it with the compensation: the relay publishes oldest
                // first, so it would otherwise go out before the compensation and, say, charge a saga
                // already compensated. While a relay is publishing it, wait for the next sweep.
                var step = AwaitedStep(stuckIn);
                var discard = await sagaRepository.DiscardUnsentCommandAsync(SagaCommandId.For(saga.Id, step), cancellationToken);
                awaitedCommand = discard.Outcome;
                if (awaitedCommand == UnsentCommand.BeingPublished)
                {
                    logger.LogInformation("Saga {SagaId}: the command it waits on in {Status} is being published; timeout left for the next sweep",
                        saga.Id, stuckIn);
                    return false;
                }

                if (awaitedCommand == UnsentCommand.DiscardedAfterAttempts)
                {
                    // Deleting stops further publishes, but an earlier attempt may have got through.
                    logger.LogWarning("Saga {SagaId}: discarding its {Step} command after {Attempts} publish attempt(s), last error: {LastError}; an attempt may have reached its consumer",
                        saga.Id, step, discard.Attempts, discard.LastError);
                }

                saga.StatusId = OrderStatus.TimedOut;
                await EnqueueTimeoutCompensationAsync(saga, stuckIn, cancellationToken);
            }

            try
            {
                // For CompletingOrder this saves only UpdatedDate, so the saga is reported again one
                // timeout later rather than on every sweep.
                await sagaRepository.SaveAsync(saga, cancellationToken);
            }
            catch (DbUpdateConcurrencyException) when (attempt < MaxTransitionAttempts)
            {
                logger.LogInformation("Saga {SagaId}: concurrent update while timing it out; checking again (attempt {Attempt} of {MaxAttempts})",
                    saga.Id, attempt + 1, MaxTransitionAttempts);
                continue;
            }

            if (stuckIn == OrderStatus.CompletingOrder)
            {
                // The payment was taken: compensating would cancel a paid order. A person finishes it.
                logger.LogError("Saga {SagaId}: payment succeeded but Orders has not confirmed order {OrderId} as completed within the timeout; not compensated, finish the order by hand",
                    saga.Id, saga.OrderId);
                return false;
            }

            if (stuckIn == OrderStatus.StockReserved
                && awaitedCommand is UnsentCommand.AlreadySent or UnsentCommand.DiscardedAfterAttempts)
            {
                // CreatePaymentCommand went out, or may have, but no outcome came back: Payments may
                // have charged and lost its reply. The order is cancelled and the stock released regardless.
                logger.LogError("Saga {SagaId}: timed out waiting for payment; payment outcome unknown, check Payments for correlation id {CorrelationId}. Order {OrderId} cancelled, stock released",
                    saga.Id, saga.Id, saga.OrderId);
                return true;
            }

            logger.LogWarning("Saga {SagaId}: timed out in {Status}; compensated ({AwaitedCommand} command)",
                saga.Id, stuckIn, awaitedCommand switch
                {
                    UnsentCommand.Discarded => "unsent, discarded",
                    UnsentCommand.DiscardedAfterAttempts => "attempted, discarded",
                    _ => "sent",
                });
            return true;
        }
    }

    /// <summary>The step whose reply a saga waits for in <paramref name="status"/>.</summary>
    private static string AwaitedStep(OrderStatus status) => status switch
    {
        OrderStatus.Started => SagaCommandId.CreateOrder,
        OrderStatus.OrderCreated => SagaCommandId.ReserveStock,
        OrderStatus.StockReserved => SagaCommandId.CreatePayment,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Not a status the timeout compensates."),
    };

    /// <summary>
    /// Gives back what a saga stuck in <paramref name="stuckIn"/> holds. Stock is released only after
    /// StockReservedEvent arrived: in OrderCreated the reservation may never have happened, and
    /// releasing it would invent stock (a late StockReservedEvent releases it, see OnStockReservedAsync).
    /// </summary>
    private async Task EnqueueTimeoutCompensationAsync(CheckoutSagaState saga, OrderStatus stuckIn, CancellationToken cancellationToken)
    {
        var context = DeserializeContext(saga.ContextData);
        var reason = $"Checkout timed out waiting in {stuckIn}";

        if (stuckIn == OrderStatus.StockReserved)
        {
            await EnqueueReleaseStockAsync(saga, context, cancellationToken);
        }

        // In Started the saga has no order yet; a late OrderCreatedEvent cancels it (OnOrderCreatedAsync).
        if (saga.OrderId is not null)
        {
            await EnqueueCancelOrderAsync(saga, reason, cancellationToken);
        }

        await EnqueueCheckoutFailedAsync(saga, context, reason, cancellationToken);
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
    /// <para>
    /// For a saga already <see cref="OrderStatus.TimedOut"/>, <paramref name="afterTimeout"/> (when
    /// given) handles the late reply instead: it enqueues whatever undoes what the reply brought, may
    /// record on the saga, and returns <c>false</c> when there is nothing to undo (nothing is saved).
    /// The status stays TimedOut.
    /// </para>
    /// </summary>
    private Task<bool> TransitionAsync(
        Guid correlationId,
        string trigger,
        OrderStatus expected,
        OrderStatus next,
        Func<CheckoutSagaState, Task> enqueueCommands,
        CancellationToken cancellationToken,
        Action<CheckoutSagaState>? apply = null,
        Func<CheckoutSagaState, Task<bool>>? afterTimeout = null)
        => TransitionAsync(correlationId, trigger, expected, _ => new SagaStep(next, enqueueCommands), cancellationToken, apply, afterTimeout);

    /// <summary>
    /// As above, for a step whose result depends on the saga: <paramref name="chooseStep"/> picks the
    /// target status and its commands from the saga loaded on each attempt.
    /// </summary>
    private async Task<bool> TransitionAsync(
        Guid correlationId,
        string trigger,
        OrderStatus expected,
        Func<CheckoutSagaState, SagaStep> chooseStep,
        CancellationToken cancellationToken,
        Action<CheckoutSagaState>? apply = null,
        Func<CheckoutSagaState, Task<bool>>? afterTimeout = null)
    {
        for (var attempt = 1; ; attempt++)
        {
            var saga = await GetSagaAsync(correlationId, cancellationToken);
            if (saga.StatusId == OrderStatus.TimedOut && afterTimeout is not null)
            {
                if (!await afterTimeout(saga))
                {
                    logger.LogInformation("Saga {SagaId}: {Trigger} arrived after the saga timed out; nothing to undo",
                        saga.Id, trigger);
                    return false;
                }
            }
            else
            {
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
            }

            try
            {
                await sagaRepository.SaveAsync(saga, cancellationToken);
                return true;
            }
            catch (DbUpdateConcurrencyException) when (attempt < MaxTransitionAttempts)
            {
                logger.LogInformation("Saga {SagaId}: concurrent update while handling {Trigger}; checking again (attempt {Attempt} of {MaxAttempts})",
                    saga.Id, trigger, attempt + 1, MaxTransitionAttempts);
            }
        }
    }

    private async Task<CheckoutSagaState> GetSagaAsync(Guid correlationId, CancellationToken cancellationToken)
    {
        var saga = await sagaRepository.GetAsync(correlationId, cancellationToken);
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
