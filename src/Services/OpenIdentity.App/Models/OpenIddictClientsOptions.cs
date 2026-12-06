using Mango.Core.Options;
using Microsoft.Extensions.Options;
using System.ComponentModel.DataAnnotations;

namespace OpenIdentity.App.Models;

/// <summary>
/// The OpenIddict clients <see cref="DbInitializer"/> seeds, bound from <c>OpenIddict:Clients</c> and
/// validated when the host starts. The AppHost overrides the redirect URIs with the active
/// frontends' endpoints (<c>OpenIddict__Clients__*</c>).
/// </summary>
public class OpenIddictClientsOptions
{
    public const string SectionName = "OpenIddict:Clients";

    /// <summary>Mango.Web: authorization code + PKCE, confidential.</summary>
    [ValidateObjectMembers]
    public MangoWebClientOptions MangoWeb { get; set; } = new();

    /// <summary>The React SPA: authorization code + PKCE, public.</summary>
    [ValidateObjectMembers]
    public MangoSpaClientOptions MangoSpa { get; set; } = new();

    /// <summary>Machine-to-machine: client credentials.</summary>
    [ValidateObjectMembers]
    public MangoServicesClientOptions MangoServices { get; set; } = new();
}

public class MangoWebClientOptions
{
    [Required(ErrorMessage = "OpenIddict:Clients:MangoWeb:ClientId is required.")]
    public string ClientId { get; set; } = "mango";

    [Required(ErrorMessage = "OpenIddict:Clients:MangoWeb:ClientSecret is required.")]
    public string? ClientSecret { get; set; }

    [AbsoluteHttpUrl(ErrorMessage = "OpenIddict:Clients:MangoWeb:RedirectUri must be an absolute http or https URL.")]
    public string RedirectUri { get; set; } = "https://localhost:7002/signin-oidc";

    [AbsoluteHttpUrl(ErrorMessage = "OpenIddict:Clients:MangoWeb:PostLogoutUri must be an absolute http or https URL.")]
    public string PostLogoutUri { get; set; } = "https://localhost:7002/signout-callback-oidc";
}

public class MangoSpaClientOptions
{
    [Required(ErrorMessage = "OpenIddict:Clients:MangoSpa:ClientId is required.")]
    public string ClientId { get; set; } = "mango-spa";

    [AbsoluteHttpUrl(ErrorMessage = "OpenIddict:Clients:MangoSpa:RedirectUri must be an absolute http or https URL.")]
    public string RedirectUri { get; set; } = "http://localhost:5173/callback";

    [AbsoluteHttpUrl(ErrorMessage = "OpenIddict:Clients:MangoSpa:SilentRedirectUri must be an absolute http or https URL.")]
    public string SilentRedirectUri { get; set; } = "http://localhost:5173/silent-callback";

    [AbsoluteHttpUrl(ErrorMessage = "OpenIddict:Clients:MangoSpa:PostLogoutUri must be an absolute http or https URL.")]
    public string PostLogoutUri { get; set; } = "http://localhost:5173";
}

public class MangoServicesClientOptions
{
    [Required(ErrorMessage = "OpenIddict:Clients:MangoServices:ClientId is required.")]
    public string ClientId { get; set; } = "mango-services";

    [Required(ErrorMessage = "OpenIddict:Clients:MangoServices:ClientSecret is required.")]
    public string? ClientSecret { get; set; }
}
