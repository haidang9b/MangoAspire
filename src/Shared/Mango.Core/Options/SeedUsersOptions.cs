using Microsoft.Extensions.Options;
using System.ComponentModel.DataAnnotations;

namespace Mango.Core.Options;

/// <summary>
/// Development seed accounts created on first run by the identity providers.
///
/// Both Identity.API (Duende) and OpenIdentity.App (OpenIddict) bind this same
/// shape, and the values must match between them: the AppHost IdentityType
/// switch changes which provider issues tokens, and a differing Id would change
/// the OIDC subject claim that carts and orders are keyed by.
///
/// Registered with <c>AddSeedUsersOptions</c> (Mango.Infrastructure), which validates both accounts
/// when the host starts, so an account is never created with an empty password.
/// </summary>
public class SeedUsersOptions
{
    public const string SectionName = "SeedUsers";

    [ValidateObjectMembers]
    public SeedUserOptions Admin { get; set; } = new();

    [ValidateObjectMembers]
    public SeedUserOptions Customer { get; set; } = new();
}

public class SeedUserOptions
{
    private const string RequiredMessage = "SeedUsers:<Admin|Customer>:{0} is required.";

    /// <summary>Fixed primary key, issued as the OIDC subject claim.</summary>
    [Required(ErrorMessage = RequiredMessage)]
    public string Id { get; set; } = string.Empty;

    [Required(ErrorMessage = RequiredMessage)]
    public string UserName { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = RequiredMessage)]
    public string Password { get; set; } = string.Empty;

    [Required(ErrorMessage = RequiredMessage)]
    public string Role { get; set; } = string.Empty;

    public string FirstName { get; set; } = string.Empty;

    public string LastName { get; set; } = string.Empty;

    public string PhoneNumber { get; set; } = string.Empty;

    /// <summary>Display name, for providers that store a single name field.</summary>
    public string FullName => $"{FirstName} {LastName}".Trim();
}
