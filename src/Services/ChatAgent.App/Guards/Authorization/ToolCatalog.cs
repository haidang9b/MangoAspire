using System.Collections.Frozen;

namespace ChatAgent.App.Guards.Authorization;

/// <summary>
/// The kernel functions this agent exposes, and which of them change state.
/// </summary>
/// <remarks>
/// Maintained by hand alongside <c>Plugins/*.cs</c>, and kept honest by
/// <c>ToolCatalogTests</c>, which imports the plugin classes the way the agent does and fails when
/// a function the kernel exposes is not listed here, or vice versa. A new tool that nobody adds to
/// <see cref="WriteFunctions"/> would otherwise skip authorization silently, which is the failure
/// this catalogue exists to prevent.
/// <para>
/// Each <see cref="KernelFunctionAttribute"/> names its function explicitly, after its method.
/// Without a name, Semantic Kernel drops the "Async" suffix, so the runtime name no longer matched
/// any name here and no write tool was ever authorized (BUGHUNT-001).
/// </para>
/// </remarks>
public static class ToolCatalog
{
    /// <summary>
    /// Functions that mutate state and therefore require authorization before they run.
    /// </summary>
    /// <remarks>
    /// Not <c>CheckoutAsync</c>: it places no order, it only tells the customer to check out
    /// themselves. As a write it was refused on every call, because the default enabled list never
    /// listed it (BUGHUNT-001). The day it changes state it belongs here, and in
    /// <see cref="ToolAuthorizationOptions.DefaultEnabledWriteTools"/>.
    /// </remarks>
    public static readonly FrozenSet<string> WriteFunctions = new[]
    {
        "AddProductAsync",
        "ApplyCouponAsync",
        "RemoveCouponAsync",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Every exposed function name. Also used by the answer fact checker: a draft that names one
    /// of these is leaking internals, whatever else it got right.
    /// </summary>
    public static readonly FrozenSet<string> AllFunctionNames = new[]
    {
        // CartPlugin
        "ApplyCouponAsync",
        "RemoveCouponAsync",
        "AddProductAsync",
        "GetCurrentCartAsync",
        // CheckoutPlugin
        "CheckoutAsync",
        // CouponsPlugin
        "GetCouponAsync",
        // ProductsPlugin
        "GetAllProductsAsync",
        "SearchProductsAsync",
        "GetProductByIdAsync",
        "GetCategoriesAsync",
        "SearchStoreInfoAsync",
        // WebSearchPlugin
        "SearchWebAsync",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static bool IsWrite(string? functionName)
        => !string.IsNullOrEmpty(functionName) && WriteFunctions.Contains(functionName);
}
