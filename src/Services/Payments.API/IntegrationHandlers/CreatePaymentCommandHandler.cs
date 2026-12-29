using Mango.Infrastructure.Extensions;
using Payments.API.Features;

namespace Payments.API.IntegrationHandlers;

public class CreatePaymentCommandHandler(
    ISender mediator,
    ILogger<CreatePaymentCommandHandler> logger
) : IIntegrationEventHandler<CreatePaymentCommand>
{
    public async Task HandleAsync(CreatePaymentCommand @event, CancellationToken cancellationToken)
    {
        logger.LogInformation("Handling CreatePaymentCommand: {CorrelationId}, OrderId: {OrderId}",
            @event.CorrelationId, @event.OrderId);

        var result = await mediator.SendAsync(new ProcessPayment.Command
        {
            CorrelationId = @event.CorrelationId,
            OrderId = @event.OrderId,
            OrderTotal = @event.OrderTotal,
            PaymentToken = @event.PaymentToken,
            CardLast4 = @event.CardLast4,
            Email = @event.Email
        }, cancellationToken);
        result.ThrowIfInvalid();
    }
}
