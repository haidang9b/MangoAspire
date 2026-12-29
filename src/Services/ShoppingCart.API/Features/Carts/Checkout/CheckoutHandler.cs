using Mango.Core.Auth;
using Mango.Core.Exceptions;
using Mango.Events.Orders;
using Mango.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using Polly;
using Refit;
using ShoppingCart.API.Dtos;
using ShoppingCart.API.Services;
using System.Net;
using System.Text.Json;

namespace ShoppingCart.API.Features.Carts.Checkout;

internal class CheckoutHandler(
        ShoppingCartDbContext dbContext,
        ICouponsApi couponsApi,
        IOutbox outbox,
        ICurrentUserContext currentUser,
        ILogger<CheckoutHandler> logger
    ) : IRequestHandler<CheckoutDto, ResultModel<bool>>
{
    /// <summary>Tolerance when comparing the client's total against the server's.</summary>
    /// <remarks>
    /// The SPA computes its total in JavaScript, so it arrives via IEEE-754 while the server works
    /// in decimal - 18.99 x 3 can legitimately differ by a cent.
    /// </remarks>
    private const decimal TotalComparisonTolerance = 0.01m;

    internal const string OrderTotalNotPositiveMessage = "The order total must be greater than zero.";

    internal const string CouponNotAvailableMessage = "That coupon is no longer available, please review your order.";

    internal const string CouponUnverifiedMessage = "Could not verify that coupon right now.";

    public async Task<ResultModel<bool>> HandleAsync(CheckoutDto request, CancellationToken cancellationToken)
    {
        var checkOutHeader = request.CheckoutRequestDto;

        // 1. Get current cart. Products are included because prices come from the replicated
        // catalogue, never from the request.
        var cartHeader = await dbContext.CartHeaders
            .Include(u => u.CartDetails)
                .ThenInclude(d => d.Product)
            .FirstOrDefaultAsync(u => u.UserId == currentUser.UserId, cancellationToken)
            ?? throw new DataVerificationException("Cart not found");

        if (cartHeader.CartDetails.Count == 0)
        {
            throw new DataVerificationException("Cart is empty");
        }

        var subtotal = cartHeader.CartDetails.Sum(d => d.Product.Price * d.Count);

        // A total of zero cannot be paid. It used to reach Payments, whose refusal dead-lettered
        // the payment and left the saga holding the reserved stock for good.
        if (subtotal <= 0)
        {
            throw new DataVerificationException(OrderTotalNotPositiveMessage);
        }

        // 2. The coupon is whatever the cart holds, not whatever the request claims. Reading it
        // from the request let a client omit the code and skip verification altogether.
        var couponCode = cartHeader.CouponCode;
        decimal discountTotal = 0m;

        if (!string.IsNullOrEmpty(couponCode))
        {
            // Coupons.API checks every rule (active, expiry, minimum order, a discount below the
            // subtotal, uses left) and counts this cart's use before anything is published. A
            // checkout whose saga fails gets the use back when its order is cancelled.
            var redemption = await RedeemCouponAsync(couponCode, cartHeader.Id, subtotal, cancellationToken);
            discountTotal = redemption.DiscountAmount;
        }

        var orderTotal = subtotal - discountTotal;

        // Coupons.API already refuses a discount that covers the subtotal; this keeps a zero total
        // out of the event whatever it answers.
        if (orderTotal <= 0)
        {
            throw new DataVerificationException(OrderTotalNotPositiveMessage);
        }

        // Logged rather than rejected for now. The published totals are already the server's, so
        // the security objective is met; promoting this to a hard failure needs the client-side
        // rounding differences to be quiet first.
        if (Math.Abs(checkOutHeader.OrderTotal - orderTotal) > TotalComparisonTolerance)
        {
            logger.LogWarning(
                "Checkout total mismatch for user {UserId}: client sent {ClientTotal}, server computed {ServerTotal}.",
                cartHeader.UserId, checkOutHeader.OrderTotal, orderTotal);
        }

        // 3. Simulated tokenisation: the card stops here. In a real system the browser sends the
        // card straight to the payment provider and only the token reaches our API. The token is
        // random, never derived from the card number, so nothing downstream can recover the card.
        var paymentToken = $"tok_{Guid.NewGuid():N}";
        var cardLast4 = GetCardLast4(checkOutHeader.CardNumber);

        // 4. Build the event that starts the checkout saga. It carries the token and the last four
        // digits only, so the outbox row written below holds no card data either.
        var checkedOutEvent = new CartCheckedOutEvent
        {
            UserId = cartHeader.UserId,
            CartId = cartHeader.Id,
            FirstName = checkOutHeader.FirstName,
            LastName = checkOutHeader.LastName,
            Email = checkOutHeader.Email,
            Phone = checkOutHeader.Phone,
            // Server-computed values, not the client's. Everything downstream — the orchestrator,
            // Orders and Payments — treats this event as authoritative.
            CouponCode = couponCode ?? string.Empty,
            PaymentToken = paymentToken,
            CardLast4 = cardLast4,
            DiscountTotal = discountTotal,
            OrderTotal = orderTotal,
            PickupDate = checkOutHeader.PickupDate,
            CartTotalItems = cartHeader.CartDetails.Sum(x => x.Count),
            CartDetails = cartHeader.CartDetails.Select(d => new CartCheckedOutEvent.CartDetailsDto
            {
                Id = d.Id,
                CartHeaderId = d.CartHeaderId,
                Count = d.Count,
                ProductId = d.ProductId,
                // Orders keeps what was bought, at the price the subtotal above was computed from.
                ProductName = d.Product.Name,
                Price = d.Product.Price,
            }).ToList()
        };

        // 5. Clear the cart and record the event in one SaveChangesAsync: both commit or neither
        // does. The outbox relay publishes the event once the transaction has committed.
        dbContext.CartHeaders.Remove(cartHeader);
        outbox.Enqueue(checkedOutEvent);

        await dbContext.SaveChangesAsync(cancellationToken);

        return ResultModel<bool>.Create(true);
    }

    /// <summary>
    /// Counts the cart's coupon use in Coupons.API. A refusal (400) becomes a 400 here with
    /// Coupons.API's reason; anything else fails closed, as <c>ApplyCoupon</c> does.
    /// </summary>
    private async Task<CouponRedemptionDto> RedeemCouponAsync(string couponCode, Guid cartId, decimal subtotal, CancellationToken cancellationToken)
    {
        ResultModel<CouponRedemptionDto> result;
        try
        {
            result = await couponsApi.RedeemCouponAsync(new RedeemCouponRequestDto
            {
                Code = couponCode,
                CartId = cartId,
                Subtotal = subtotal
            }, cancellationToken);
        }
        catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.BadRequest)
        {
            var refusal = await ReadRefusalAsync(ex);
            throw new DataVerificationException(refusal ?? CouponNotAvailableMessage, ex);
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TimeoutException or ExecutionRejectedException
            || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // Coupons.API answered with an error, could not be reached, timed out or is behind an
            // open circuit. A use it may have counted stays with this cart, so checking the same
            // cart out again reuses it.
            throw new DataVerificationException(CouponUnverifiedMessage, ex);
        }

        return result?.Data ?? throw new DataVerificationException(CouponNotAvailableMessage);
    }

    /// <summary>The <c>errorMessage</c> of Coupons.API's 400 body, or null if it has none.</summary>
    private static async Task<string?> ReadRefusalAsync(ApiException ex)
    {
        try
        {
            var body = await ex.GetContentAsAsync<ResultModel<string>>();
            return string.IsNullOrWhiteSpace(body?.ErrorMessage) ? null : body.ErrorMessage;
        }
        catch (Exception readError) when (readError is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>The card's last four digits, ignoring spaces and dashes; null if it has fewer.</summary>
    private static string? GetCardLast4(string? cardNumber)
    {
        var digits = new string((cardNumber ?? string.Empty).Where(char.IsAsciiDigit).ToArray());

        return digits.Length >= 4 ? digits[^4..] : null;
    }
}
