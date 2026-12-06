using Mango.Infrastructure.Outbox;

namespace Orders.API.Features.Orders;

public class CreateOrder
{
    public class Command : IIdentifiedCommand<Guid>
    {
        public required Guid CorrelationId { get; init; }

        public required CartCheckedOutEvent Event { get; init; }

        public Guid Id { get; set; }

        public Guid CreateDefaultResponse()
        {
            return Guid.NewGuid();
        }
    }

    public class Validator : AbstractValidator<Command>
    {
        public Validator()
        {
            RuleFor(x => x.Event).NotNull();
            RuleFor(x => x.Event.UserId).NotEmpty();
            RuleFor(x => x.Event.Email).NotEmpty().EmailAddress();
            // Exactly four ASCII digits: anything longer could be more of the card.
            RuleFor(x => x.Event.CardLast4).Matches("^[0-9]{4}$").When(x => x.Event.CardLast4 is not null);
        }
    }

    internal class Handler(
        OrdersDbContext dbContext,
        IOutbox outbox
    ) : IRequestHandler<Command, ResultModel<Guid>>
    {
        public async Task<ResultModel<Guid>> HandleAsync(Command request, CancellationToken cancellationToken)
        {
            var @event = request.Event;

            var orderHeader = new OrderHeader
            {
                Id = Guid.NewGuid(),
                CartTotalItems = @event.CartTotalItems,
                UserId = @event.UserId,
                CartId = @event.CartId,
                FirstName = @event.FirstName,
                LastName = @event.LastName,
                OrderDetails = new List<OrderDetails>(),
                CardLast4 = @event.CardLast4,
                CouponCode = @event.CouponCode,
                DiscountTotal = @event.DiscountTotal,
                Email = @event.Email,
                OrderTime = DateTime.Now,
                OrderTotal = @event.OrderTotal,
                PaymentStatus = false,
                Phone = @event.Phone,
                PickupDate = @event.PickupDate,
                Status = Enums.OrderStatus.Processing
            };

            // A message from before BUG-ORDER-001 has no name or price: its lines keep null and 0,
            // which the clients show as "details unavailable". No rule refuses them, because a
            // validation failure would dead-letter the command and strand the saga.
            foreach (var detail in @event.CartDetails)
            {
                orderHeader.OrderDetails.Add(new OrderDetails
                {
                    ProductId = detail.ProductId,
                    Count = detail.Count,
                    ProductName = detail.ProductName,
                    Price = detail.Price,
                });
            }

            dbContext.OrderHeaders.Add(orderHeader);
            await outbox.EnqueueAsync(new OrderCreatedEvent(request.CorrelationId, orderHeader.Id), cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);

            return ResultModel<Guid>.Create(orderHeader.Id);
        }
    }
}
