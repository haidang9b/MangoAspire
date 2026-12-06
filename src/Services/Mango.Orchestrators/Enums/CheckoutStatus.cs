namespace Mango.Orchestrators.Enums;

public enum OrderStatus
{
    Started,

    CartCreated,

    OrderCreated,

    StockReserved,

    StockReservedFailed,

    PaymentInitiated,

    /// <summary>Failed before the saga recorded where: see StockReservedFailed and PaymentFailed.</summary>
    Failed,

    Completed,

    PaymentFailed,

    /// <summary>
    /// Payment succeeded and <c>CompleteOrderCommand</c> is out; the saga is Completed only when
    /// Orders.API confirms with <c>OrderCompletedEvent</c>. Never compensated: the payment was taken.
    /// </summary>
    CompletingOrder,

    /// <summary>
    /// Waited in Started, OrderCreated or StockReserved longer than <c>SagaTimeout:Timeout</c>; the
    /// timeout sweeper compensated it.
    /// </summary>
    TimedOut
}
