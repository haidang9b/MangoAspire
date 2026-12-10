using Mango.Core.Hosting;
using Mango.Infrastructure.Extensions;
using Mango.ServiceDefaults;
using OpenIdentity.App.Services;
using Quartz;

namespace OpenIdentity.App.Extensions;

public static class WebApplicationBuilderExtensions
{
    public static WebApplicationBuilder AddOpenIdentityServices(this WebApplicationBuilder builder)
    {
        builder.AddServiceDefaults();

        // Add services to the container.
        builder.Services.AddControllersWithViews();

        builder.AddNpgsqlDbContext<ApplicationDbContext>(ResourceNames.Databases.OpenIdentity);

        // Login counts failed passwords (lockoutOnFailure), so guessing one costs a 15-minute lockout
        // every five attempts.
        builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
            {
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                options.Lockout.AllowedForNewUsers = true;
            })
            .AddEntityFrameworkStores<ApplicationDbContext>()
            .AddDefaultTokenProviders();

        builder.Services.AddAccountRateLimiting();

        var corsOrigins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ??
            ["http://localhost:5173"];
        builder.Services.AddCors(options =>
        {
            options.AddPolicy("spa", policy =>
            {
                policy.WithOrigins(corsOrigins)
                    .AllowAnyHeader()
                    .AllowAnyMethod();
            });
        });

        // Runs OpenIddict's pruning job, which deletes tokens and authorizations that are no longer
        // valid (expired, revoked, redeemed) once they are older than 14 days, the OpenIddict
        // default. Without it every sign-in and refresh left its rows in the database for good. The
        // in-memory store is enough: the schedule is rebuilt at start-up and nothing else is queued.
        builder.Services.AddQuartz(options =>
        {
            options.UseSimpleTypeLoader();
            options.UseInMemoryStore();
        });
        builder.Services.AddQuartzHostedService(options => options.WaitForJobsToComplete = true);

        builder.Services.AddOpenIddict()
            .AddCore(options =>
            {
                options.UseEntityFrameworkCore()
                       .UseDbContext<ApplicationDbContext>();

                options.UseQuartz();
            })
            .AddServer(options =>
            {
                options.SetTokenEndpointUris("/connect/token")
                       .SetAuthorizationEndpointUris("/connect/authorize")
                       .SetUserInfoEndpointUris("/connect/userinfo")
                       .SetEndSessionEndpointUris("/connect/endsession")
                       // The SPA revokes its tokens on sign-out. OpenIddict handles this endpoint
                       // itself (no passthrough) and advertises it in discovery.
                       .SetRevocationEndpointUris("/connect/revoke");

                options.AllowAuthorizationCodeFlow()
                       .RequireProofKeyForCodeExchange()
                       .AllowClientCredentialsFlow()
                       .AllowRefreshTokenFlow();

                // Downstream APIs validate access tokens with plain AddJwtBearer,
                // which cannot decrypt OpenIddict's default JWE tokens. Emit
                // signed-only (JWS) access tokens, like Duende does.
                options.DisableAccessTokenEncryption();

                options.RegisterScopes("openid", "profile", "email", "roles", "mango", "offline_access");

                // Use ASP.NET Core Data Protection and endpoint generation
                options.UseAspNetCore()
                       .EnableTokenEndpointPassthrough()
                       .EnableAuthorizationEndpointPassthrough()
                       .EnableUserInfoEndpointPassthrough()
                       .EnableEndSessionEndpointPassthrough();

                // Match Identity.API pattern: Use persistent certificates for development for cross-restart token validity.
                if (builder.Environment.IsDevelopment())
                {
                    options.AddDevelopmentEncryptionCertificate()
                           .AddDevelopmentSigningCertificate();
                }
            })
            .AddValidation(options =>
            {
                options.UseLocalServer();
                options.UseAspNetCore();
            });

        builder.Services.AddOpenIdentitySeedOptions(builder.Configuration);

        builder.Services.AddScoped<IDbInitializer, DbInitializer>();

        builder.Services.AddCacheManager();
        builder.Services.AddScoped<UserProfileCache>();

        return builder;
    }

    /// <summary>
    /// The seed accounts and the seeded OpenIddict clients, both validated when the host starts, so
    /// a missing secret or a malformed redirect URI stops the service before it seeds anything.
    /// </summary>
    public static IServiceCollection AddOpenIdentitySeedOptions(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSeedUsersOptions(configuration);

        services.AddOptions<OpenIddictClientsOptions>()
            .Bind(configuration.GetSection(OpenIddictClientsOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        return services;
    }
}
