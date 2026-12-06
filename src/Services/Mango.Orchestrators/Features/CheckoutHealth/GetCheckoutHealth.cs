using Mango.Core.Domain;
using Mango.Orchestrators.Data;
using Mango.Orchestrators.Dtos;
using Mediator.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Mango.Orchestrators.Features.CheckoutHealth;

/// <summary>
/// How many checkouts reached each saga step (checked out → order created → stock reserved →
/// payment succeeded), how many are still running, and where the failed ones stopped.
/// </summary>
public class GetCheckoutHealth
{
    public class Query : IQuery<CheckoutHealthDto>
    {
        internal class Handler(SagaDbContext dbContext) : IRequestHandler<Query, ResultModel<CheckoutHealthDto>>
        {
            // CartCreated and PaymentInitiated are never set by the saga today; they are mapped
            // so that a row in either status is still counted. CompletingOrder has been paid but is
            // in progress until Orders confirms the order: it counts as payment succeeded only once
            // Completed, so the Completed tile and the tiles' sum stay consistent.
            private static readonly OrderStatus[] InProgress =
                [OrderStatus.Started, OrderStatus.CartCreated, OrderStatus.OrderCreated, OrderStatus.StockReserved, OrderStatus.PaymentInitiated,
                 OrderStatus.CompletingOrder];

            // Legacy Failed rows reached order created: both paths that set Failed ran after OrderCreatedEvent.
            // TimedOut rows count as checked out only: where they stopped is not stored (it is logged).
            private static readonly OrderStatus[] ReachedOrderCreated =
                [OrderStatus.OrderCreated, OrderStatus.StockReserved, OrderStatus.PaymentInitiated, OrderStatus.StockReservedFailed,
                 OrderStatus.PaymentFailed, OrderStatus.Failed, OrderStatus.CompletingOrder, OrderStatus.Completed];

            private static readonly OrderStatus[] ReachedStockReserved =
                [OrderStatus.StockReserved, OrderStatus.PaymentInitiated, OrderStatus.PaymentFailed, OrderStatus.CompletingOrder,
                 OrderStatus.Completed];

            public async Task<ResultModel<CheckoutHealthDto>> HandleAsync(Query request, CancellationToken cancellationToken)
            {
                var countsByStatus = await dbContext.CheckoutSagaStates
                    .AsNoTracking()
                    .GroupBy(saga => saga.StatusId)
                    .Select(group => new { Status = group.Key, Count = group.Count() })
                    .ToDictionaryAsync(row => row.Status, row => row.Count, cancellationToken);

                int CountOf(params OrderStatus[] statuses) => statuses.Sum(status => countsByStatus.GetValueOrDefault(status));

                var health = new CheckoutHealthDto
                {
                    CheckedOut = countsByStatus.Values.Sum(),
                    OrderCreated = CountOf(ReachedOrderCreated),
                    StockReserved = CountOf(ReachedStockReserved),
                    PaymentSucceeded = CountOf(OrderStatus.Completed),
                    InProgress = CountOf(InProgress),
                    FailedAtStockReservation = CountOf(OrderStatus.StockReservedFailed),
                    FailedAtPayment = CountOf(OrderStatus.PaymentFailed),
                    FailedAtUnknownStep = CountOf(OrderStatus.Failed),
                    FailedByTimeout = CountOf(OrderStatus.TimedOut),
                };

                return ResultModel<CheckoutHealthDto>.Create(health);
            }
        }
    }
}
