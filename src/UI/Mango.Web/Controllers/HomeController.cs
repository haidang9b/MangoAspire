using Mango.Core.Auth;
using Mango.RestApis.Requests;
using Mango.Web.Models;
using Mango.Web.Services;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Diagnostics;

namespace Mango.Web.Controllers;

public class HomeController : Controller
{
    private readonly ILogger<HomeController> _logger;
    private readonly IProductsApi _productsApi;
    private readonly ICartApi _cartApi;
    private readonly ICurrentUserContext _currentUserContext;

    public HomeController(
        ILogger<HomeController> logger,
        IProductsApi productsApi,
        ICartApi cartApi,
        ICurrentUserContext currentUserContext
    )
    {
        _logger = logger;
        _productsApi = productsApi;
        _cartApi = cartApi;
        _currentUserContext = currentUserContext;
    }

    public async Task<IActionResult> Index(int pageIndex = 1, int pageSize = 9)
    {
        var result = await _productsApi.GetProductsAsync(pageIndex, pageSize);
        if (result != null && !result.IsError && result.Data != null)
        {
            return View(result.Data);
        }
        return View(new PaginatedItemsDto<ProductDto>());
    }

    [HttpGet]
    [Authorize]
    public async Task<IActionResult> Details(Guid productId)
    {
        var result = await _productsApi.GetProductByIdAsync(productId);

        if (result != null && !result.IsError)
        {
            return View(result.Data);
        }
        return NotFound();
    }

    [HttpPost]
    [ActionName(nameof(Details))]
    [Authorize]
    public async Task<IActionResult> DetailsPost(ProductDto productDto)
    {
        var addToCartDto = new AddToCartRequestDto
        {
            ProductId = productDto.Id,
            Count = productDto.Count,
            CouponCode = string.Empty,
        };


        var addToCartResponse = await _cartApi.AddToCartAsync(addToCartDto);
        if (addToCartResponse != null && !addToCartResponse.IsError)
        {
            return RedirectToAction(nameof(Index));
        }
        return View(productDto);
    }

    public IActionResult Privacy()
    {
        return View();
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }

    [Authorize]
    public async Task<IActionResult> Login()
    {
        return RedirectToAction(nameof(Index));
    }

    // POST only, so a GET from any page cannot sign the user out. The token is checked here rather
    // than by the global filter: it is tied to the signed-in user, so once the local session has
    // lapsed (sliding expiry, or an expired access token) the filter would answer a blank 400
    // before SignOut runs, and the identity provider's session would never end. A request without
    // a signed-in user must instead come from this site: a cross-site form post also arrives
    // without the SameSite=Lax auth cookie, and would otherwise delete a live session's cookie.
    [HttpPost]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> Logout([FromServices] IAntiforgery antiforgery)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            try
            {
                await antiforgery.ValidateRequestAsync(HttpContext);
            }
            catch (AntiforgeryValidationException)
            {
                return BadRequest();
            }
        }
        else if (!IsSameOriginRequest(Request))
        {
            return BadRequest();
        }

        return SignOut("Cookies", "oidc");
    }

    /// <summary>
    /// True when the browser says the request came from this origin: <c>Sec-Fetch-Site</c> when it
    /// sends one (a page cannot forge it), else an <c>Origin</c> equal to this site's, which browsers
    /// send on every POST. A request with neither is refused.
    /// </summary>
    private static bool IsSameOriginRequest(HttpRequest request)
    {
        var fetchSite = request.Headers["Sec-Fetch-Site"].ToString();
        if (!string.IsNullOrEmpty(fetchSite))
        {
            return string.Equals(fetchSite, "same-origin", StringComparison.OrdinalIgnoreCase);
        }

        var origin = request.Headers.Origin.ToString();
        return !string.IsNullOrEmpty(origin)
            && string.Equals(origin, $"{request.Scheme}://{request.Host.Value}", StringComparison.OrdinalIgnoreCase);
    }
}
