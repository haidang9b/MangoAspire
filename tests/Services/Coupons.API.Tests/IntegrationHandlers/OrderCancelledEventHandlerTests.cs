using Coupons.API.IntegrationHandlers;
using FluentValidation;
using Mango.Core.Domain;
using Mango.Events.Orders;
using Mediator.Abstractions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Coupons.API.Tests.IntegrationHandlers;

public class OrderCancelledEventHandlerTests
{
    private readonly Mock<ISender> _senderMock = new();

    [Fact]
    public async Task HandleAsync_When_EventCarriesCartAndCoupon_Then_GivesTheUseBackKeyedByTheEventId()
    {
        // Arrange
        var cartId = Guid.NewGuid();
        var @event = new OrderCancelledEvent(Guid.NewGuid(), Guid.NewGuid()) { CartId = cartId, CouponCode = "SAVE10" };
        ReleaseCouponRedemption.Command? sent = null;
        _senderMock
            .Setup(s => s.SendAsync(It.IsAny<ReleaseCouponRedemption.Command>(), It.IsAny<CancellationToken>()))
            .Callback<IRequest<ResultModel<bool>>, CancellationToken>((command, _) => sent = (ReleaseCouponRedemption.Command)command)
            .ReturnsAsync(ResultModel<bool>.Create(true));
        var handler = new OrderCancelledEventHandler(_senderMock.Object, NullLogger<OrderCancelledEventHandler>.Instance);

        // Act
        await handler.HandleAsync(@event, CancellationToken.None);

        // Assert - the event id is what IdentifiedBehavior de-duplicates a redelivery on.
        sent.ShouldNotBeNull();
        sent.Id.ShouldBe(@event.Id);
        sent.CartId.ShouldBe(cartId);
        sent.CouponCode.ShouldBe("SAVE10");
    }

    [Fact]
    public async Task HandleAsync_When_GivenTheConsumerToken_Then_PassesItToTheMediator()
    {
        // Arrange - REFACTOR-CONFIG-001: a shutdown cancels the release in progress.
        var @event = new OrderCancelledEvent(Guid.NewGuid(), Guid.NewGuid()) { CartId = Guid.NewGuid(), CouponCode = "SAVE10" };
        var handler = new OrderCancelledEventHandler(_senderMock.Object, NullLogger<OrderCancelledEventHandler>.Instance);
        using var consumerStopping = new CancellationTokenSource();

        // Act
        await handler.HandleAsync(@event, consumerStopping.Token);

        // Assert
        _senderMock.Verify(s => s.SendAsync(It.IsAny<ReleaseCouponRedemption.Command>(), consumerStopping.Token), Times.Once);
    }

    [Theory]
    [InlineData(false, "SAVE10")]   // an order from before BUG-COUPON-001: no cart id, no use counted
    [InlineData(true, "")]          // an order without a coupon
    [InlineData(true, null)]
    public async Task HandleAsync_When_NoCartIdOrNoCoupon_Then_GivesNothingBack(bool hasCartId, string? couponCode)
    {
        // Arrange
        var @event = new OrderCancelledEvent(Guid.NewGuid(), Guid.NewGuid())
        {
            CartId = hasCartId ? Guid.NewGuid() : null,
            CouponCode = couponCode
        };
        var handler = new OrderCancelledEventHandler(_senderMock.Object, NullLogger<OrderCancelledEventHandler>.Instance);

        // Act
        await handler.HandleAsync(@event, CancellationToken.None);

        // Assert
        _senderMock.Verify(s => s.SendAsync(It.IsAny<ReleaseCouponRedemption.Command>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task HandleAsync_When_ReleaseCouponRedemptionFailsValidation_Then_ThrowsSoTheMessageIsDeadLettered()
    {
        // Arrange - REFACTOR-VALIDATION-001: validation returns its failure; acked, the message would be lost.
        _senderMock.Setup(s => s.SendAsync(It.IsAny<ReleaseCouponRedemption.Command>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResultModel<bool>.Invalid([new ValidationError("Id", "NotEmptyValidator", "invalid")]));
        var handler = new OrderCancelledEventHandler(_senderMock.Object, NullLogger<OrderCancelledEventHandler>.Instance);

        // Act
        var act = () => handler.HandleAsync(new OrderCancelledEvent(Guid.NewGuid(), Guid.NewGuid()) { CartId = Guid.NewGuid(), CouponCode = "SAVE10" }, CancellationToken.None);

        // Assert
        await act.ShouldThrowAsync<ValidationException>();
    }
}
