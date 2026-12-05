using EventBus.Events;

namespace Mango.Events.Orders;

/// <summary>
/// The checkout saga failed or timed out and has compensated (order cancelled, stock released where
/// it was reserved). ShoppingCart.API restores the customer's cart from it, because checkout deleted
/// the cart when the saga started.
/// </summary>
/// <remarks>
/// Published by the orchestrator through its outbox with a deterministic id per saga, so a
/// redelivery or a replay of the failure carries the same id and restores the cart once. It carries
/// no card data or payment token.
/// </remarks>
public record CheckoutFailedEvent : IntegrationEvent
{
    public Guid CorrelationId { get; init; }

    /// <summary>The cart that was checked out (deleted at checkout); for tracing only.</summary>
    public Guid CartId { get; init; }

    public required string UserId { get; init; }

    public string? CouponCode { get; init; }

    public IEnumerable<CartItem> Items { get; init; } = [];

    public required string Reason { get; init; }

    public record CartItem
    {
        public Guid ProductId { get; init; }

        public int Count { get; init; }
    }
}
