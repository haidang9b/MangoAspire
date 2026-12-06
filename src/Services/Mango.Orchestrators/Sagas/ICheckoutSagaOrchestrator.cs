namespace Mango.Orchestrators.Sagas;

/// <summary>
/// Interface for the Checkout Saga Orchestrator.
/// Orchestrates the checkout workflow across multiple services.
/// </summary>
public interface ICheckoutSagaOrchestrator
{
    /// <summary>
    /// Starts a new checkout saga when a cart is checked out.
    /// </summary>
    Task StartAsync(CartCheckedOutEvent @event, CancellationToken cancellationToken);

    /// <summary>
    /// Handles the order created event, proceeding to stock reservation.
    /// </summary>
    Task OnOrderCreatedAsync(OrderCreatedEvent @event, CancellationToken cancellationToken);

    /// <summary>
    /// Handles successful stock reservation, proceeding to payment.
    /// </summary>
    Task OnStockReservedAsync(StockReservedEvent @event, CancellationToken cancellationToken);

    /// <summary>
    /// Handles stock reservation failure, triggering compensating actions.
    /// </summary>
    Task OnStockFailedAsync(StockReservationFailedEvent @event, CancellationToken cancellationToken);

    /// <summary>
    /// Handles successful payment: asks Orders to complete the order and waits for its confirmation.
    /// </summary>
    Task OnPaymentSucceededAsync(PaymentSucceededEvent @event, CancellationToken cancellationToken);

    /// <summary>
    /// Handles Orders' confirmation that the order is completed, completing the saga.
    /// </summary>
    Task OnOrderCompletedAsync(OrderCompletedEvent @event, CancellationToken cancellationToken);

    /// <summary>
    /// Handles payment failure, triggering compensating actions.
    /// </summary>
    Task OnPaymentFailedAsync(PaymentFailedEvent @event, CancellationToken cancellationToken);

    /// <summary>
    /// Times out a saga the sweeper found waiting since before <paramref name="stuckSince"/>, if it is
    /// still waiting: compensates it by state and moves it to TimedOut, or, for a paid saga
    /// (CompletingOrder), only reports it. Returns <c>true</c> when it compensated.
    /// </summary>
    Task<bool> TimeOutAsync(Guid sagaId, DateTime stuckSince, CancellationToken cancellationToken);
}
