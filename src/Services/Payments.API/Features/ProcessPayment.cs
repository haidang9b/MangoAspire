using Microsoft.Extensions.Options;
using Payments.API.Configurations;

namespace Payments.API.Features;

public class ProcessPayment
{
    public class Command : ICommand<bool>
    {
        public required Guid CorrelationId { get; init; }
        public required Guid OrderId { get; init; }
        public required decimal OrderTotal { get; init; }
        /// <summary>
        /// Opaque token for the card; Payments never receives the card itself. Missing only on a
        /// command queued before SEC-PCI-001.
        /// </summary>
        public required string? PaymentToken { get; init; }
        public string? CardLast4 { get; init; }
        public required string Email { get; init; }
    }

    public class Validator : AbstractValidator<Command>
    {
        public Validator()
        {
            // The one rule left: without a CorrelationId there is no saga to tell. Anything else a
            // payment cannot go ahead with (no token, no order, a total of zero or less) is declined
            // by the handler, because a validation failure dead-letters the message and strands
            // the saga with the stock reserved.
            RuleFor(x => x.CorrelationId).NotEmpty();
        }
    }

    internal class Handler(
        IEventBus eventBus,
        IOptionsMonitor<PaymentOptions> options,
        ILogger<Handler> logger
    ) : IRequestHandler<Command, ResultModel<bool>>
    {
        internal const string MissingPaymentTokenReason = "Payment declined: no payment token";
        internal const string NonPositiveTotalReason = "Payment declined: the order total must be greater than zero";
        internal const string MissingOrderReason = "Payment declined: no order id";

        public async Task<ResultModel<bool>> HandleAsync(Command request, CancellationToken cancellationToken)
        {
            logger.LogInformation("Processing payment for Order {OrderId}, Amount: {Amount}",
                request.OrderId, request.OrderTotal);

            // No outbox here (no database), so bound the direct publish: the bus's own retries could
            // otherwise hold this consumer for minutes.
            using var publishTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            publishTimeout.CancelAfter(TimeSpan.FromSeconds(60));

            // Declined, not rejected: PaymentFailedEvent lets the saga release stock and cancel.
            if (GetDeclineReason(request) is { } declineReason)
            {
                logger.LogWarning("Payment declined for order {OrderId}: {Reason}", request.OrderId, declineReason);
                await eventBus.PublishAsync(new PaymentFailedEvent(request.CorrelationId, declineReason), publishTimeout.Token);
                return ResultModel<bool>.Create(false, true, declineReason);
            }

            // Simulated provider call. The saga's CorrelationId is the idempotency key (one charge per
            // checkout), but nothing is charged here, so it is only logged. A real provider call must
            // pass it, so the provider can de-duplicate a redelivered or re-published
            // CreatePaymentCommand. Until then, and until Payments has a processed-message store of
            // its own (REL-SAGA-001 follow-up), nothing here stops a second charge.
            var idempotencyKey = request.CorrelationId;
            logger.LogInformation("Charging order {OrderId} with idempotency key {IdempotencyKey}",
                request.OrderId, idempotencyKey);
            await Task.Delay(100, cancellationToken);

            if (options.CurrentValue.PaymentSucceeded)
            {
                logger.LogInformation("Payment succeeded for order {OrderId}", request.OrderId);
                await eventBus.PublishAsync(new PaymentSucceededEvent(request.CorrelationId), publishTimeout.Token);
                return ResultModel<bool>.Create(true);
            }
            else
            {
                logger.LogWarning("Payment failed for order {OrderId}", request.OrderId);
                await eventBus.PublishAsync(new PaymentFailedEvent(request.CorrelationId, "Payment declined"), publishTimeout.Token);
                return ResultModel<bool>.Create(false, true, "Payment declined");
            }
        }

        /// <summary>Why the payment cannot go ahead at all, or null when it can be charged.</summary>
        private static string? GetDeclineReason(Command request)
        {
            if (string.IsNullOrWhiteSpace(request.PaymentToken))
            {
                return MissingPaymentTokenReason;
            }

            if (request.OrderTotal <= 0)
            {
                return NonPositiveTotalReason;
            }

            return request.OrderId == Guid.Empty ? MissingOrderReason : null;
        }
    }
}
