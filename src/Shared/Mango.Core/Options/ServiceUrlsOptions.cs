using Mango.Core.Hosting;

namespace Mango.Core.Options;

/// <summary>
/// Configuration options for service URLs.
/// Used for service-to-service communication.
/// </summary>
/// <remarks>
/// The defaults are the Aspire resource names, which service discovery resolves. Services register
/// these options with <c>AddServiceUrlsOptions</c> (Mango.Infrastructure), which validates them when
/// the host starts.
/// </remarks>
public class ServiceUrlsOptions
{
    public const string SectionName = "ServiceUrls";

    [AbsoluteHttpUrl(ErrorMessage = "ServiceUrls:ProductsApi must be an absolute http or https URL.")]
    public string ProductsApi { get; set; } = $"https://{ResourceNames.Services.ProductsApi}";

    [AbsoluteHttpUrl(ErrorMessage = "ServiceUrls:ShoppingCartApi must be an absolute http or https URL.")]
    public string ShoppingCartApi { get; set; } = $"https://{ResourceNames.Services.ShoppingCartApi}";

    [AbsoluteHttpUrl(ErrorMessage = "ServiceUrls:CouponsApi must be an absolute http or https URL.")]
    public string CouponsApi { get; set; } = $"https://{ResourceNames.Services.CouponsApi}";

    [AbsoluteHttpUrl(ErrorMessage = "ServiceUrls:IdentityApp must be an absolute http or https URL.")]
    public string IdentityApp { get; set; } = $"https://{ResourceNames.Services.IdentityApp}";

    [AbsoluteHttpUrl(ErrorMessage = "ServiceUrls:OrdersApi must be an absolute http or https URL.")]
    public string OrdersApi { get; set; } = $"https://{ResourceNames.Services.OrdersApi}";

    [AbsoluteHttpUrl(ErrorMessage = "ServiceUrls:ChatAgentApp must be an absolute http or https URL.")]
    public string ChatAgentApp { get; set; } = $"https://{ResourceNames.Services.ChatAgentApp}";
}
