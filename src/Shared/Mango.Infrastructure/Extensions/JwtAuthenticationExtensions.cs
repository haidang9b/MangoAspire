using Mango.Core.Auth;
using Mango.Core.Options;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Mango.Infrastructure.Extensions;

public static class JwtAuthenticationExtensions
{
    /// <summary>The API scope every Mango access token must carry.</summary>
    public const string MangoScope = "mango";

    extension(IServiceCollection services)
    {
        /// <summary>
        /// Validates access tokens issued by whichever identity provider the AppHost started
        /// (authority from <c>ServiceUrls:IdentityApp</c>) and registers the shared
        /// <see cref="AuthPolicies"/> plus <see cref="AuthorizationOptionsExtensions.AdminPolicy"/>.
        /// The single place every API configures token validation.
        /// </summary>
        /// <param name="configuration">
        /// Supplies <c>ServiceUrls:IdentityApp</c>, validated at startup (<c>AddServiceUrlsOptions</c>).
        /// </param>
        /// <param name="audience">
        /// This API's own audience, one of <see cref="ApiAudiences"/>. A token whose <c>aud</c> does
        /// not name it is rejected with 401, whoever signed it.
        /// </param>
        public IServiceCollection AddMangoJwtAuthentication(IConfiguration configuration, string audience)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(audience);

            services.AddServiceUrlsOptions(configuration);

            services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    options.TokenValidationParameters = new TokenValidationParameters
                    {
                        // Both providers name every API in a user token (Duende: one API resource
                        // per audience holding the mango scope; OpenIddict: the token's resources),
                        // so the SPA's and Mango.Web's tokens, and user tokens forwarded between
                        // services, pass. A token issued for another API only, or with no API
                        // audience at all (client credentials), does not.
                        ValidateAudience = true,
                        ValidAudience = audience
                    };
                });

            // The authority comes from the validated options, so a malformed ServiceUrls:IdentityApp
            // stops the service at startup instead of failing the first token validation.
            services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
                .Configure<IOptions<ServiceUrlsOptions>, IServiceProvider>((options, serviceUrls, serviceProvider) =>
                {
                    options.Authority = serviceUrls.Value.IdentityApp;
                    // docker-compose runs Development containers against http://identity.api:8080, and
                    // JwtBearer refuses a plain-http authority on every request unless this is off.
                    // Any other environment, or none registered, keeps requiring HTTPS metadata.
                    options.RequireHttpsMetadata =
                        serviceProvider.GetService<IHostEnvironment>()?.IsDevelopment() != true;
                });

            services.AddAuthorizationBuilder()
                .AddPolicy(AuthPolicies.ApiScope, policy => policy.RequireMangoScope())
                .AddPolicy(AuthPolicies.AdminOnly, policy => policy
                    .RequireMangoScope()
                    .RequireRole(AuthRoles.Admin));

            // The "Admin" policy that Mango.Orchestrators' checkout health, Coupons.API's coupon
            // admin and Products.API's store settings require (AuthorizationOptionsExtensions).
            services.AddAuthorization(options => options.AddAdminPolicy());

            return services;
        }
    }

    extension(AuthorizationPolicyBuilder policy)
    {
        /// <summary>
        /// Requires an authenticated caller whose token carries the <c>mango</c> scope.
        /// Duende emits one <c>scope</c> claim per scope; OpenIddict emits a single
        /// space-delimited claim. <c>RequireClaim("scope", "mango")</c> would pass under one and
        /// fail under the other, so the claim values are split before matching.
        /// </summary>
        public AuthorizationPolicyBuilder RequireMangoScope() => policy
            .RequireAuthenticatedUser()
            .RequireAssertion(context => context.User.FindAll("scope")
                .SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                .Contains(MangoScope));
    }
}
