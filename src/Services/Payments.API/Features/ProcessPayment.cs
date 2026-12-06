using EventBus.Events;
using Mango.Core.Exceptions;
using Mango.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using Payments.API.Configurations;
using Payments.API.Data;
using Payments.API.Data.EntityTypeConfigurations;
using Payments.API.Entities;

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
        PaymentDbContext dbContext,
        IOutbox outbox,
        IOptionsMonitor<PaymentOptions> options,
        TimeProvider timeProvider,
        ILogger<Handler> logger
    ) : IRequestHandler<Command, ResultModel<bool>>
    {
        internal const string MissingPaymentTokenReason = "Payment declined: no payment token";
        internal const string NonPositiveTotalReason = "Payment declined: the order total must be greater than zero";
        internal const string MissingOrderReason = "Payment declined: no order id";

        /// <summary>
        /// Savepoint taken before the claim insert, inside <c>TxBehavior</c>'s transaction.
        /// </summary>
        private const string ClaimSavepoint = "process_payment_claim";

        public async Task<ResultModel<bool>> HandleAsync(Command request, CancellationToken cancellationToken)
        {
            logger.LogInformation("Processing payment for Order {OrderId}, Amount: {Amount}",
                request.OrderId, request.OrderTotal);

            // One payment per checkout (REL-PAY-001): a redelivered or re-published command finds the
            // recorded payment and gets its result back, without a second charge.
            var recorded = await FindRecordedAsync(request, cancellationToken);
            if (recorded is not null)
            {
                return Repeat(recorded, request);
            }

            var payment = new Payment
            {
                Id = Guid.NewGuid(),
                CorrelationId = request.CorrelationId,
                OrderId = request.OrderId,
                Amount = request.OrderTotal,
                Status = PaymentStatus.Pending,
                CreatedAt = timeProvider.GetUtcNow().UtcDateTime
            };

            if (!await TryClaimAsync(payment, cancellationToken))
            {
                var winner = await FindRecordedAsync(request, cancellationToken)
                    ?? throw new InvalidOperationException(
                        $"The payment claim for order {request.OrderId} lost a race, but no payment is recorded.");
                return Repeat(winner, request);
            }

            // Declined, not rejected: PaymentFailedEvent lets the saga release stock and cancel.
            if (GetDeclineReason(request) is { } declineReason)
            {
                logger.LogWarning("Payment declined for order {OrderId}: {Reason}", request.OrderId, declineReason);
                return await DeclineAsync(payment, declineReason, cancellationToken);
            }

            // Simulated provider call, after the claim, so a concurrent copy of this command waits on
            // the claim instead of charging too. The saga's CorrelationId is the idempotency key: a
            // real provider call must pass it, because a rolled-back attempt runs this charge again,
            // either in-process (TxBehavior's execution strategy retries a transient failure of the
            // outcome save or the commit) or on redelivery.
            var idempotencyKey = request.CorrelationId;
            logger.LogInformation("Charging order {OrderId} with idempotency key {IdempotencyKey}",
                request.OrderId, idempotencyKey);
            await Task.Delay(100, cancellationToken);

            if (options.CurrentValue.PaymentSucceeded)
            {
                logger.LogInformation("Payment succeeded for order {OrderId}", request.OrderId);
                return await SucceedAsync(payment, cancellationToken);
            }
            else
            {
                logger.LogWarning("Payment failed for order {OrderId}", request.OrderId);
                return await DeclineAsync(payment, "Payment declined", cancellationToken);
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

        /// <summary>The payment recorded for this checkout or this order, if any.</summary>
        private async Task<Payment?> FindRecordedAsync(Command request, CancellationToken cancellationToken)
        {
            var matches = await dbContext.Payments
                .AsNoTracking()
                .Where(p => p.CorrelationId == request.CorrelationId || p.OrderId == request.OrderId)
                .ToListAsync(cancellationToken);

            return matches.FirstOrDefault(p => p.CorrelationId == request.CorrelationId) ?? matches.FirstOrDefault();
        }

        /// <summary>
        /// Inserts the payment as <see cref="PaymentStatus.Pending"/>. On PostgreSQL a concurrent copy's
        /// insert waits on the unique index until the first copy commits, then fails with 23505:
        /// <see langword="false"/> means that copy won and this one must not charge.
        /// </summary>
        private async Task<bool> TryClaimAsync(Payment payment, CancellationToken cancellationToken)
        {
            dbContext.Payments.Add(payment);

            // PostgreSQL aborts the transaction on the unique violation handled below. EF Core's
            // automatic savepoint (AutoSavepointsEnabled, on by default) already rolls back to
            // __EFSavePoint before the exception reaches us; this explicit one is belt and braces, so
            // the transaction stays usable for reading the winner even if auto-savepoints are turned
            // off. Without a transaction (EF InMemory in unit tests) there is nothing to undo.
            var savepointTx = dbContext.Database.CurrentTransaction is { SupportsSavepoints: true } tx ? tx : null;
            if (savepointTx is not null)
            {
                await savepointTx.CreateSavepointAsync(ClaimSavepoint, cancellationToken);
            }

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
                return true;
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException
            {
                SqlState: PostgresErrorCodes.UniqueViolation,
                ConstraintName: PaymentConfiguration.CorrelationIdIndex or PaymentConfiguration.OrderIdIndex
            })
            {
                if (savepointTx is not null)
                {
                    await savepointTx.RollbackToSavepointAsync(ClaimSavepoint, cancellationToken);
                }

                // Only the rejected claim is dropped; nothing else is pending on this context yet.
                dbContext.Entry(payment).State = EntityState.Detached;

                logger.LogInformation("Payment for order {OrderId} was claimed concurrently; not charging again",
                    payment.OrderId);
                return false;
            }
        }

        /// <summary>
        /// A repeat returns the recorded result and enqueues nothing: the first result was committed
        /// with the payment and the outbox relay delivers it. A repeat whose details differ is
        /// rejected, so it is dead-lettered for investigation and the recorded payment stands.
        /// </summary>
        private ResultModel<bool> Repeat(Payment recorded, Command request)
        {
            if (recorded.CorrelationId != request.CorrelationId
                || recorded.OrderId != request.OrderId
                || recorded.Amount != request.OrderTotal)
            {
                logger.LogWarning(
                    "Payment command for order {OrderId}, correlation {CorrelationId}, amount {Amount} does not match payment {PaymentId} (order {RecordedOrderId}, correlation {RecordedCorrelationId}, amount {RecordedAmount}); not charging",
                    request.OrderId, request.CorrelationId, request.OrderTotal,
                    recorded.Id, recorded.OrderId, recorded.CorrelationId, recorded.Amount);
                throw new DataVerificationException(
                    $"Payment {recorded.Id} is already recorded for this checkout or order with different details.");
            }

            logger.LogInformation("Payment for order {OrderId} already processed as {Status}; not charging again",
                request.OrderId, recorded.Status);

            return recorded.Status switch
            {
                PaymentStatus.Succeeded => ResultModel<bool>.Create(true),
                PaymentStatus.Failed => ResultModel<bool>.Create(false, true, recorded.FailureReason ?? "Payment declined"),
                _ => throw new InvalidOperationException($"Payment {recorded.Id} is recorded as {recorded.Status}, not as an outcome.")
            };
        }

        private async Task<ResultModel<bool>> SucceedAsync(Payment payment, CancellationToken cancellationToken)
        {
            payment.Status = PaymentStatus.Succeeded;
            await RecordAsync(payment, new PaymentSucceededEvent(payment.CorrelationId), cancellationToken);
            return ResultModel<bool>.Create(true);
        }

        private async Task<ResultModel<bool>> DeclineAsync(Payment payment, string reason, CancellationToken cancellationToken)
        {
            payment.Status = PaymentStatus.Failed;
            payment.FailureReason = reason;
            await RecordAsync(payment, new PaymentFailedEvent(payment.CorrelationId, reason), cancellationToken);
            return ResultModel<bool>.Create(false, true, reason);
        }

        /// <summary>
        /// Writes the outcome and its result event in one save; <c>TxBehavior</c> commits both with the
        /// claim, and the outbox relay publishes the event. The event's Id is the payment's.
        /// </summary>
        private async Task RecordAsync(Payment payment, IntegrationEvent result, CancellationToken cancellationToken)
        {
            result.Id = payment.Id;
            await outbox.EnqueueAsync(result, cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }
}
