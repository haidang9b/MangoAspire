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
/// when the host starts.
///
/// The password is optional (BUGHUNT-001, SEC-CRED-001 step 1). It lives only in each provider's
/// <c>appsettings.Development.json</c>, so outside Development it comes from an environment
/// variable or secret, or not at all; each seeder skips an account without one and logs a
/// warning naming its key, so an account is never created with an empty or published password.
/// </summary>
/// <remarks>
/// Validated here rather than with attributes on <see cref="SeedUserOptions"/>: the same type
/// serves both accounts, so only the parent knows whether a missing value is
/// <c>SeedUsers:Admin:Role</c> or <c>SeedUsers:Customer:Role</c>, the key an operator
/// searches for.
/// </remarks>
public class SeedUsersOptions : IValidatableObject
{
    public const string SectionName = "SeedUsers";

    public SeedUserOptions Admin { get; set; } = new();

    public SeedUserOptions Customer { get; set; } = new();

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        => Validate(Admin, nameof(Admin)).Concat(Validate(Customer, nameof(Customer)));

    private static IEnumerable<ValidationResult> Validate(SeedUserOptions? account, string name)
    {
        var path = $"{SectionName}:{name}";
        if (account is null)
        {
            yield return new ValidationResult($"{path} is required.", [name]);
            yield break;
        }

        (string Field, string Value)[] required =
        [
            (nameof(SeedUserOptions.Id), account.Id),
            (nameof(SeedUserOptions.UserName), account.UserName),
            (nameof(SeedUserOptions.Role), account.Role),
        ];

        foreach (var (field, value) in required)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                yield return new ValidationResult($"{path}:{field} is required.", [$"{name}.{field}"]);
            }
        }
    }
}

public class SeedUserOptions
{
    /// <summary>Fixed primary key, issued as the OIDC subject claim.</summary>
    public string Id { get; set; } = string.Empty;

    public string UserName { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    public string Role { get; set; } = string.Empty;

    public string FirstName { get; set; } = string.Empty;

    public string LastName { get; set; } = string.Empty;

    public string PhoneNumber { get; set; } = string.Empty;

    /// <summary>Display name, for providers that store a single name field.</summary>
    public string FullName => $"{FirstName} {LastName}".Trim();
}
