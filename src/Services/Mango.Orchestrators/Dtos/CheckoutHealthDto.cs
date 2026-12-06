namespace Mango.Orchestrators.Dtos;

public record CheckoutHealthDto
{
    public int CheckedOut { get; init; }
    public int OrderCreated { get; init; }
    public int StockReserved { get; init; }
    public int PaymentSucceeded { get; init; }
    public int InProgress { get; init; }
    public int FailedAtStockReservation { get; init; }
    public int FailedAtPayment { get; init; }
    public int FailedAtUnknownStep { get; init; }
    public int FailedByTimeout { get; init; }
}
