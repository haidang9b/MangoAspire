using Mango.Core.Auth;
using Mango.RestApis.Requests;
using Mango.Web.Models;
using Mango.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;
using ApiException = Refit.ApiException;

namespace Mango.Web.Controllers;

public class CartController : Controller
{
    /// <summary>The furthest a time zone is from UTC (UTC+14), in minutes.</summary>
    private const int MaxUtcOffsetMinutes = 14 * 60;

    private readonly ICartApi _cartApi;
    private readonly ICouponsApi _couponsApi;

    private readonly ICurrentUserContext _currentUserContext;

    public CartController(ICartApi cartApi, ICouponsApi couponsApi, ICurrentUserContext currentUserContext)
    {
        _cartApi = cartApi;
        _couponsApi = couponsApi;
        _currentUserContext = currentUserContext;
    }

    [Authorize]
    public async Task<IActionResult> Index()
    {
        return View(await LoadCartDtoBasedOnLoggedInUser());
    }

    // POST only, so the antiforgery check applies: a GET that removes a line could be fired by any page.
    [HttpPost]
    [Authorize]
    public async Task<IActionResult> Remove(Guid cartDetailsId)
    {
        var response = await _cartApi.RemoveFromCartAsync(cartDetailsId);

        if (response != null && !response.IsError)
        {
            return RedirectToAction(nameof(Index));
        }
        return BackToCartWithError(response?.ErrorMessage, "We could not remove that item. Please try again.");
    }

    [HttpPost]
    [Authorize]
    public async Task<IActionResult> RemoveCoupon(CartDto cartDto)
    {
        var response = await _cartApi.RemoveCouponAsync();

        if (response != null && !response.IsError)
        {
            return RedirectToAction(nameof(Index));
        }
        return BackToCartWithError(response?.ErrorMessage, "We could not remove the coupon. Please try again.");
    }

    [HttpPost]
    [Authorize]
    public async Task<IActionResult> ApplyCoupon(CartDto cartDto)
    {
        var response = await _cartApi.ApplyCouponAsync(new ApplyCouponRequestDto
        {
            CouponCode = cartDto.CartHeader.CouponCode ?? string.Empty
        });

        if (response != null && !response.IsError)
        {
            return RedirectToAction(nameof(Index));
        }
        return BackToCartWithError(response?.ErrorMessage, "We could not apply that coupon. Please check the code and try again.");
    }

    /// <summary>
    /// Back to the cart with the service's reason for a refused change, or <paramref name="fallback"/>.
    /// The 4xx refusals throw and go through <c>RefitExceptionFilter</c>; this is a 200 that says
    /// <c>IsError</c>.
    /// </summary>
    private IActionResult BackToCartWithError(string? errorMessage, string fallback)
    {
        TempData["Error"] = string.IsNullOrWhiteSpace(errorMessage) ? fallback : errorMessage;
        return RedirectToAction(nameof(Index));
    }

    [Authorize]
    public async Task<IActionResult> Checkout()
    {
        return View(await LoadCartDtoBasedOnLoggedInUser());
    }

    [HttpPost]
    [Authorize]
    public async Task<IActionResult> Checkout(CartDto cartDto, int? pickupUtcOffsetMinutes)
    {
        var pickupUtc = ToUtcPickupTime(cartDto.CartHeader.PickupDateTime, pickupUtcOffsetMinutes);

        // Server-side guard: pick-up time must be in the future
        if (pickupUtc <= DateTime.UtcNow)
        {
            ModelState.AddModelError(
                "CartHeader.PickupDateTime",
                "Pick-up time must be a future date and time.");
            TempData["Error"] = "Please select a valid future pick-up time.";
            return await CheckoutAgainAsync(cartDto);
        }

        try
        {
            var response = await _cartApi.CheckoutAsync(new CheckoutRequestDto
            {
                CardNumber = cartDto.CartHeader.CardNumber,
                CVV = cartDto.CartHeader.CVV,
                Email = cartDto.CartHeader.Email,
                ExpiryMonthYear = cartDto.CartHeader.ExpiryMonthYear,
                OrderTotal = cartDto.CartHeader.OrderTotal,
                FirstName = cartDto.CartHeader.FirstName,
                LastName = cartDto.CartHeader.LastName,
                CartTotalItems = cartDto.CartDetails.Count(),
                PickupDate = pickupUtc,
                CouponCode = cartDto.CartHeader.CouponCode,
                DiscountTotal = cartDto.CartHeader.DiscountTotal,
                Phone = cartDto.CartHeader.Phone
            });

            if (response.IsError)
            {
                TempData["Error"] = response.ErrorMessage;
                return RedirectToAction(nameof(Checkout));
            }
            return RedirectToAction(nameof(Confirmation));
        }
        catch (Exception ex)
        {
            // A rejected checkout lands here. A refusal (400) says why, such as a missing card
            // number or a coupon that is used up; show that rather than the generic message.
            var reason = ex is ApiException apiException ? await ReadRefusalAsync(apiException) : null;
            TempData["Error"] = reason
                ?? "We could not place your order. Please check your details, including the card number and CVV, and try again.";
            return await CheckoutAgainAsync(cartDto);
        }
    }

    /// <summary>
    /// The checkout page again after a refusal. The posted form carries no cart lines, so the cart
    /// is reloaded (else the page says "Nothing to checkout"); the pick-up time entered is kept, and
    /// the other fields come back from ModelState.
    /// </summary>
    private async Task<IActionResult> CheckoutAgainAsync(CartDto posted)
    {
        var freshCart = await LoadCartDtoBasedOnLoggedInUser();
        if (freshCart?.CartHeader != null)
        {
            freshCart.CartHeader.PickupDateTime = posted.CartHeader.PickupDateTime;
        }
        return View(nameof(Checkout), freshCart);
    }

    /// <summary>
    /// The pick-up time as UTC. The datetime-local input posts the browser's wall time without an
    /// offset, so the checkout page's script also posts the browser's offset in minutes, as
    /// <c>Date.getTimezoneOffset()</c> gives it (UTC minus local time). Without a usable offset,
    /// the time is read in the server's time zone, as before.
    /// </summary>
    private static DateTime ToUtcPickupTime(DateTime pickup, int? browserUtcOffsetMinutes)
    {
        // Time zones run from UTC-12 to UTC+14; a year away from either end of DateTime, adding
        // the offset cannot overflow (an empty input binds as DateTime.MinValue).
        if (browserUtcOffsetMinutes is { } offset && Math.Abs(offset) <= MaxUtcOffsetMinutes
            && pickup.Year is > 1 and < 9999)
        {
            return DateTime.SpecifyKind(pickup.AddMinutes(offset), DateTimeKind.Utc);
        }

        return pickup.ToUniversalTime();
    }

    /// <summary>
    /// Why the service refused the call: the <c>errorMessage</c> of a business or validation
    /// refusal (a <c>ResultModel</c> body) or a ProblemDetails <c>detail</c>. Null for a server
    /// error, whose detail is an internal exception message, and for a body with neither.
    /// </summary>
    private static async Task<string?> ReadRefusalAsync(ApiException exception)
    {
        if ((int)exception.StatusCode >= 500 || !exception.HasContent)
        {
            return null;
        }

        try
        {
            var body = await exception.GetContentAsAsync<RefusalBody>();
            if (!string.IsNullOrWhiteSpace(body?.ErrorMessage))
            {
                return body.ErrorMessage;
            }
            return string.IsNullOrWhiteSpace(body?.Detail) ? null : body.Detail;
        }
        catch (Exception readError) when (readError is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private sealed record RefusalBody(string? ErrorMessage, string? Detail);

    [Authorize]
    public async Task<IActionResult> Confirmation()
    {
        return View();
    }

    [NonAction]
    private async Task<CartDto> LoadCartDtoBasedOnLoggedInUser()
    {
        var response = await _cartApi.GetCartByUserIdAsync(_currentUserContext.UserId);
        CartDto cartDto = new();
        if (response != null && !response.IsError)
        {
            cartDto = response.Data;
        }
        else
        {
            cartDto = new();

        }
        if (cartDto?.CartHeader != null)
        {
            if (!string.IsNullOrEmpty(cartDto.CartHeader.CouponCode))
            {
                var coupon = await _couponsApi.GetCouponAsync(cartDto.CartHeader.CouponCode);
                if (coupon != null && !coupon.IsError && coupon.Data != null)
                {
                    cartDto.CartHeader.DiscountTotal = coupon.Data.DiscountAmount;
                }
            }

            foreach (var detail in cartDto.CartDetails)
            {
                cartDto.CartHeader.OrderTotal += (detail.Product.Price * detail.Count);
            }

            cartDto.CartHeader.OrderTotal -= cartDto.CartHeader.DiscountTotal;
        }
        return cartDto;
    }
}
