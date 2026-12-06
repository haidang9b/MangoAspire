using Mango.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Orders.API.Features.Orders;

public class CancelOrder
{
    public class Command : IIdentifiedCommand<bool>
    {
        public Guid Id { get; set; }

        public required Guid CorrelationId { get; init; }

        public required Guid OrderId { get; init; }

        public string? CancelReason { get; init; }

        public bool CreateDefaultResponse()
        {
            return false;
        }
    }

    public class Validator : AbstractValidator<Command>
    {
        public Validator()
        {
            RuleFor(x => x.OrderId).NotEmpty();
        }
    }

    internal class Handler(
        OrdersDbContext dbContext,
        IOutbox outbox
    ) : IRequestHandler<Command, ResultModel<bool>>
    {
        public async Task<ResultModel<bool>> HandleAsync(Command request, CancellationToken cancellationToken)
        {
            var order = await dbContext.OrderHeaders
                .FirstOrDefaultAsync(o => o.Id == request.OrderId, cancellationToken);

            if (order == null)
            {
                // Returned, not thrown (a deliberate exception to the DataVerificationException rule):
                // only the saga sends this command, over the bus. A missing order leaves nothing to
                // cancel, so acknowledging is right; a throw would retry and dead-letter a no-op.
                return ResultModel<bool>.Create(false, true, $"Order {request.OrderId} not found");
            }

            order.PaymentStatus = false;
            order.Status = OrderStatus.Cancelled;
            order.CancelReason = request.CancelReason;
            // The cart id and coupon let Coupons.API give the failed checkout's coupon use back.
            await outbox.EnqueueAsync(new OrderCancelledEvent(request.CorrelationId, request.OrderId)
            {
                CartId = order.CartId,
                CouponCode = order.CouponCode
            }, cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);

            return ResultModel<bool>.Create(true);
        }
    }
}
