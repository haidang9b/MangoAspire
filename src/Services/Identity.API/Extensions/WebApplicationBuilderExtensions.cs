using Identity.API.Data;
using Identity.API.Models;
using Mango.Core.Hosting;
using Mango.ServiceDefaults;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Identity.API.Extensions;

public static class WebApplicationBuilderExtensions
{
    public static WebApplicationBuilder AddIdentityApiDefaults(
        this WebApplicationBuilder builder)
    {
        builder.AddServiceDefaults();

        builder.AddNpgsqlDataSource(connectionName: ResourceNames.Databases.Identity);

        builder.Services.AddControllersWithViews();

        builder.Services.AddDbContext<ApplicationDbContext>(options =>
            options.UseNpgsql(
                    builder.Configuration.GetConnectionString(ResourceNames.Databases.Identity))
                .UseSnakeCaseNamingConvention());

        builder.EnrichNpgsqlDbContext<ApplicationDbContext>();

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

        builder.Services.AddIdentityServerConfiguration(builder.Configuration);

        return builder;
    }
}
