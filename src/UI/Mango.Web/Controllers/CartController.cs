using Mango.Core.Auth;
using Mango.RestApis.Requests;
using Mango.Web.Models;
using Mango.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Mango.Web.Controllers;

public class CartController : Controller
{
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
        return View();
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
        return View();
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
        return View();
    }

    [Authorize]
    public async Task<IActionResult> Checkout()
    {
        return View(await LoadCartDtoBasedOnLoggedInUser());
    }

    [HttpPost]
    [Authorize]
    public async Task<IActionResult> Checkout(CartDto cartDto)
    {
        // Server-side guard: pick-up time must be in the future
        if (cartDto.CartHeader.PickupDateTime <= DateTime.Now)
        {
            ModelState.AddModelError(
                "CartHeader.PickupDateTime",
                "Pick-up time must be a future date and time.");
            TempData["Error"] = "Please select a valid future pick-up time.";
            var freshCart = await LoadCartDtoBasedOnLoggedInUser();
            freshCart.CartHeader.PickupDateTime = cartDto.CartHeader.PickupDateTime;
            return View(freshCart);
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
                PickupDate = cartDto.CartHeader.PickupDateTime,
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
        catch (Exception)
        {
            // A rejected checkout, such as the 400 for a missing card number or CVV, lands here.
            TempData["Error"] = "We could not place your order. Please check your details, including the card number and CVV, and try again.";
            return View(cartDto);
        }
    }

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
