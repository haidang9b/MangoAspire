using System.Collections.Immutable;
using Mango.Core.Auth;
using Mango.Infrastructure.Extensions;
using OpenIdentity.App.Services;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace OpenIdentity.App.Controllers;

public class AuthorizationController(
    SignInManager<ApplicationUser> signInManager,
    UserManager<ApplicationUser> userManager,
    UserProfileCache userProfileCache) : Controller
{

    [HttpGet("~/connect/authorize")]
    [HttpPost("~/connect/authorize")]
    // Anti-forgery is intentionally disabled: this endpoint receives
    // form-encoded requests from OAuth clients, not from a same-origin form.
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> Authorize()
    {
        var request = HttpContext.GetOpenIddictServerRequest() ??
            throw new InvalidOperationException("The OpenID Connect request cannot be retrieved.");

        var authenticateResult = await HttpContext.AuthenticateAsync(IdentityConstants.ApplicationScheme);

        if (!authenticateResult.Succeeded)
        {
            return Challenge(
                new AuthenticationProperties
                {
                    RedirectUri = Request.PathBase + Request.Path + QueryString.Create(
                        Request.HasFormContentType ? Request.Form.ToList() : Request.Query.ToList())
                },
                IdentityConstants.ApplicationScheme);
        }

        var user = await userManager.GetUserAsync(authenticateResult.Principal) ??
            throw new InvalidOperationException("The user details cannot be retrieved.");

        var principal = await CreatePrincipalAsync(user);

        principal.SetScopes(request.GetScopes());
        SetApiResources(principal, principal.GetScopes());

        // Include the ID context
        principal.SetDestinations(GetDestinations);

        return SignIn(principal, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    [HttpPost("~/connect/token")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> Exchange()
    {
        var request = HttpContext.GetOpenIddictServerRequest() ??
            throw new InvalidOperationException("The OpenID Connect request cannot be retrieved.");

        if (request.IsClientCredentialsGrantType())
        {
            var identity = new ClaimsIdentity(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
            identity.AddClaim(Claims.Subject, request.ClientId ?? throw new InvalidOperationException());

            // Fix: Add explicit destination mapping for client credentials flow.
            identity.SetDestinations(_ => [Destinations.AccessToken]);

            var principal = new ClaimsPrincipal(identity);
            principal.SetScopes(request.GetScopes());
            // Deliberately no resources: a machine token names no API audience, so no Mango API
            // accepts it. Services forward the user's token instead (SEC-AUTH-002, OQ-2).

            return SignIn(principal, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }

        if (request.IsAuthorizationCodeGrantType() || request.IsRefreshTokenGrantType())
        {
            var authenticateResult = await HttpContext.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);

            var subject = authenticateResult.Principal?.GetClaim(Claims.Subject);
            if (string.IsNullOrEmpty(subject))
            {
                return Forbid(
                    new AuthenticationProperties
                    {
                        Items =
                        {
                            [OpenIddictServerAspNetCoreConstants.Properties.Error] = Errors.InvalidGrant,
                            [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = "The token is no longer valid."
                        }
                    },
                    OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
            }

            var user = await userManager.FindByIdAsync(subject);
            if (user == null)
            {
                return Forbid(
                    new AuthenticationProperties
                    {
                        Items =
                        {
                            [OpenIddictServerAspNetCoreConstants.Properties.Error] = Errors.InvalidGrant,
                            [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = "The token is no longer valid."
                        }
                    },
                    OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
            }

            if (!await signInManager.CanSignInAsync(user))
            {
                return Forbid(
                    new AuthenticationProperties
                    {
                        Items =
                        {
                            [OpenIddictServerAspNetCoreConstants.Properties.Error] = Errors.InvalidGrant,
                            [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = "The user is no longer allowed to sign in."
                        }
                    },
                    OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
            }

            var principal = await CreatePrincipalAsync(user);
            var requestedScopes = request.GetScopes();
            principal.SetScopes(requestedScopes);
            // A code exchange carries no scope parameter, and OpenIddict restores the granted scopes
            // only after this action returns, so read them from the code or refresh token itself.
            // Set on every exchange, so a refresh of a token issued before the per-API audiences
            // gains them too.
            SetApiResources(principal, requestedScopes.IsDefaultOrEmpty
                ? authenticateResult.Principal?.GetScopes() ?? []
                : requestedScopes);
            principal.SetDestinations(GetDestinations);

            return SignIn(principal, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }

        throw new InvalidOperationException("The specified grant type is not supported.");
    }

    [Authorize(AuthenticationSchemes = OpenIddictServerAspNetCoreDefaults.AuthenticationScheme)]
    [HttpGet("~/connect/userinfo")]
    [HttpPost("~/connect/userinfo")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> Userinfo()
    {
        var user = await userManager.GetUserAsync(User);
        if (user == null)
        {
            return Challenge(
                new AuthenticationProperties
                {
                    Items =
                    {
                        [OpenIddictServerAspNetCoreConstants.Properties.Error] = Errors.InvalidToken,
                        [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = "The specified access token is bound to an account that no longer exists."
                    }
                },
                OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }

        var userId = await userManager.GetUserIdAsync(user);
        var profile = await userProfileCache.GetAsync(userId);

        var claims = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            [Claims.Subject] = userId,
            [Claims.Name] = profile?.Name ?? profile?.UserName ?? string.Empty,
            [Claims.Email] = profile?.Email ?? string.Empty,
            [Claims.EmailVerified] = profile?.EmailConfirmed ?? false
        };

        var displayName = profile?.Name ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(displayName))
        {
            var (given, family) = SplitName(displayName);
            claims[Claims.GivenName] = given;
            claims[Claims.FamilyName] = family;
        }

        var roles = profile?.Roles ?? [];
        if (roles.Count == 1)
        {
            claims[Claims.Role] = roles[0];
        }
        else if (roles.Count > 1)
        {
            claims[Claims.Role] = roles;
        }

        return Ok(claims);
    }

    /// <summary>
    /// Names every API in "aud" when the token carries the mango scope, as Duende does through its
    /// API resources. Each API accepts only tokens naming its own audience, and the SPA, Mango.Web
    /// and services forwarding the user's token call all of them.
    /// </summary>
    private static void SetApiResources(ClaimsPrincipal principal, ImmutableArray<string> scopes)
    {
        if (scopes.Contains(JwtAuthenticationExtensions.MangoScope))
        {
            principal.SetResources(ApiAudiences.All);
        }
    }

    private static IEnumerable<string> GetDestinations(Claim claim)
    {
        switch (claim.Type)
        {
            case Claims.Name:
            case Claims.Email:
                yield return Destinations.AccessToken;
                yield return Destinations.IdentityToken;
                yield break;

            case Claims.Subject:
            case Claims.Role:
                yield return Destinations.AccessToken;
                yield return Destinations.IdentityToken;
                yield break;

            default:
                yield return Destinations.AccessToken;
                yield break;
        }
    }

    private static (string GivenName, string FamilyName) SplitName(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return (string.Empty, string.Empty);
        }

        if (parts.Length == 1)
        {
            return (parts[0], string.Empty);
        }

        return (parts[0], string.Join(' ', parts.Skip(1)));
    }

    internal async Task<ClaimsPrincipal> CreatePrincipalAsync(ApplicationUser user)
    {
        var principal = await signInManager.CreateUserPrincipalAsync(user);
        var subject = principal.GetClaim(Claims.Subject);
        if (string.IsNullOrWhiteSpace(subject))
        {
            var userId = await userManager.GetUserIdAsync(user);
            principal.SetClaim(Claims.Subject, userId);
        }

        var name = user.Name;
        if (!string.IsNullOrWhiteSpace(name))
        {
            principal.SetClaim(Claims.Name, name);

            var (given, family) = SplitName(name);
            if (!string.IsNullOrWhiteSpace(given))
            {
                principal.SetClaim(Claims.GivenName, given);
            }

            if (!string.IsNullOrWhiteSpace(family))
            {
                principal.SetClaim(Claims.FamilyName, family);
            }
        }

        var profile = await userProfileCache.GetAsync(await userManager.GetUserIdAsync(user));
        if (principal.Identity is ClaimsIdentity identity)
        {
            ApplyRoleClaims(identity, profile?.Roles ?? []);
        }

        // Identity adds the security stamp, and GetDestinations sends any other claim to the access
        // token, which every holder can read. The stamp is the key of the user's email and phone
        // one-time codes, so it must never be issued.
        principal.RemoveClaims(userManager.Options.ClaimsIdentity.SecurityStampClaimType);

        return principal;
    }

    /// <summary>
    /// Makes the role claims exactly the user's current roles, removing them all when there are none.
    /// The principal also carries the user's stored claims, and registrations before SEC-AUTH-001
    /// stored <c>role: Admin</c> there, so keeping it for a user with no roles left kept them Admin.
    /// </summary>
    internal static void ApplyRoleClaims(ClaimsIdentity identity, IReadOnlyCollection<string> roles)
        => identity.SetClaims(Claims.Role, [.. roles]);
}
