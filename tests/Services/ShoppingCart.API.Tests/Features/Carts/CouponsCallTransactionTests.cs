using Mango.Infrastructure;
using Mango.Infrastructure.Behaviors;
using Mediator.Abstractions;
using Microsoft.Extensions.Logging.Abstractions;
using ShoppingCart.API.Features.Carts.Checkout;

namespace ShoppingCart.API.Tests.Features.Carts;

/// <summary>
/// PERF-API-001: the checkout and applying a coupon call Coupons.API and then save once, so
/// <c>TxBehavior</c> must not open a transaction around them (it would hold a connection idle in
/// that transaction for as long as the HTTP call takes).
/// </summary>
public class CouponsCallTransactionTests
{
    [Theory]
    [InlineData(typeof(CheckoutDto))]
    [InlineData(typeof(ApplyCoupon.Command))]
    public void RequestType_When_ItsHandlerCallsCouponsApi_Then_IsNotATransactionRequest(Type requestType)
    {
        // Act
        var isTransactionRequest = typeof(ITransactionRequest).IsAssignableFrom(requestType);
        var isMediatorRequest = typeof(IRequest<ResultModel<bool>>).IsAssignableFrom(requestType);

        // Assert
        isTransactionRequest.ShouldBeFalse();
        isMediatorRequest.ShouldBeTrue();
    }

    [Fact]
    public async Task HandleAsync_When_TxBehaviorRunsTheCheckout_Then_OpensNoTransaction()
    {
        // Arrange - a strict resolver throws if the behaviour touches the database at all.
        var resolver = new Mock<IDbFacadeResolver>(MockBehavior.Strict);
        var behavior = new TxBehavior<CheckoutDto, ResultModel<bool>>(
            resolver.Object, NullLogger<TxBehavior<CheckoutDto, ResultModel<bool>>>.Instance);
        var handled = false;

        // Act
        var result = await behavior.HandleAsync(
            new CheckoutDto
            {
                CheckoutRequestDto = new CheckoutRequestDto
                {
                    FirstName = "Test",
                    LastName = "User",
                    Email = "test@user.com",
                    CardNumber = "4111111111111111",
                    CVV = "737",
                    ExpiryMonthYear = "12/30"
                }
            },
            () => { handled = true; return Task.FromResult(ResultModel<bool>.Create(true)); },
            CancellationToken.None);

        // Assert
        handled.ShouldBeTrue();
        result.Data.ShouldBeTrue();
    }

    [Fact]
    public async Task HandleAsync_When_TxBehaviorRunsApplyCoupon_Then_OpensNoTransaction()
    {
        // Arrange
        var resolver = new Mock<IDbFacadeResolver>(MockBehavior.Strict);
        var behavior = new TxBehavior<ApplyCoupon.Command, ResultModel<bool>>(
            resolver.Object, NullLogger<TxBehavior<ApplyCoupon.Command, ResultModel<bool>>>.Instance);
        var handled = false;

        // Act
        var result = await behavior.HandleAsync(
            new ApplyCoupon.Command { CouponCode = "SAVE10" },
            () => { handled = true; return Task.FromResult(ResultModel<bool>.Create(true)); },
            CancellationToken.None);

        // Assert
        handled.ShouldBeTrue();
        result.Data.ShouldBeTrue();
    }
}
