using Mango.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Orders.API.Features.Orders;

public class CompleteOrder
{
    public class Command : IIdentifiedCommand<bool>
    {
        public required Guid CorrelationId { get; init; }
        public required Guid OrderId { get; init; }
        public Guid Id { get; set; }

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
        IOutbox outbox,
        ILogger<Handler> logger
    ) : IRequestHandler<Command, ResultModel<bool>>
    {
        public async Task<ResultModel<bool>> HandleAsync(Command request, CancellationToken cancellationToken)
        {
            logger.LogInformation("Completing order {OrderId}", request.OrderId);

            var order = await dbContext.OrderHeaders
                .FirstOrDefaultAsync(o => o.Id == request.OrderId, cancellationToken);

            if (order == null)
            {
                logger.LogWarning("Order not found: {OrderId}", request.OrderId);
                // Returned, not thrown (a deliberate exception to the DataVerificationException rule):
                // only the saga sends this command, over the bus. A throw would only dead-letter it;
                // the saga's timeout sweeper already reports an order that never completed.
                return ResultModel<bool>.Create(false, true, $"Order {request.OrderId} not found");
            }

            order.PaymentStatus = true;
            order.Status = OrderStatus.Completed;

            // The saga marks the checkout Completed only when this arrives, so it commits with the
            // order's new status. IdentifiedBehavior runs this handler once per order.
            await outbox.EnqueueAsync(new OrderCompletedEvent(request.CorrelationId, order.Id), cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);

            logger.LogInformation("Order {OrderId} completed successfully", request.OrderId);

            return ResultModel<bool>.Create(true);
        }
    }
}
