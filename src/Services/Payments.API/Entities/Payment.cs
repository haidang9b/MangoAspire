namespace Payments.API.Entities;

/// <summary>
/// One payment per checkout: the idempotency record that stops a repeated
/// <c>CreatePaymentCommand</c> from charging again. Unique on <see cref="CorrelationId"/> and on
/// <see cref="OrderId"/>. Holds no card data and no payment token.
/// </summary>
public class Payment : EntityBase<Guid>
{
    /// <summary>The saga's id, one per checkout; the idempotency key a provider call passes.</summary>
    public required Guid CorrelationId { get; init; }

    public required Guid OrderId { get; init; }

    /// <summary>The order total that was charged, compared exactly with a repeat's.</summary>
    public required decimal Amount { get; init; }

    public PaymentStatus Status { get; set; }

    /// <summary>Why the payment was declined; <see langword="null"/> when it succeeded.</summary>
    public string? FailureReason { get; set; }

    public DateTime CreatedAt { get; init; }
}
