using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;

namespace Coupons.API.Extensions;

/// <remarks>
/// Same policy as <c>Mango.Orchestrators.Extensions.AuthorizationOptionsExtensions</c> on the
/// checkout-health branch. Kept as a copy so the two branches merge cleanly; move both into
/// <c>Mango.Infrastructure</c> once they are on master.
/// </remarks>
public static class AuthorizationOptionsExtensions
{
    public const string AdminPolicy = "Admin";

    private const string AdminRole = "Admin";

    extension(AuthorizationOptions options)
    {
        /// <summary>
        /// Admin-only endpoints: an authenticated caller with the <c>mango</c> scope and the admin role.
        /// </summary>
        public AuthorizationOptions AddAdminPolicy()
        {
            options.AddPolicy(AdminPolicy, policy =>
            {
                policy.RequireAuthenticatedUser();
                // Duende emits one claim per scope; OpenIddict emits a single
                // space-delimited scope claim. Accept both formats.
                policy.RequireAssertion(context => context.User.FindAll("scope")
                    .SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    .Contains("mango"));
                // The role arrives as "role", or as ClaimTypes.Role when JwtBearer maps inbound
                // claims. Its case differs between providers, as the SPA's hasRole() allows for.
                policy.RequireAssertion(context => context.User.Claims.Any(claim =>
                    (claim.Type == "role" || claim.Type == ClaimTypes.Role)
                    && string.Equals(claim.Value, AdminRole, StringComparison.OrdinalIgnoreCase)));
            });

            return options;
        }
    }
}
