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

    PaymentFailed
}
