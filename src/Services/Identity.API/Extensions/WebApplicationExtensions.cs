using Identity.API.Data;
using Identity.API.Initializer;
using Mango.Infrastructure.Extensions;

namespace Identity.API.Extensions;

public static class WebApplicationExtensions
{
    public static WebApplication UseIdentityApiPipeline(this WebApplication app)
    {
        if (!app.Environment.IsDevelopment())
        {
            app.UseExceptionHandler("/Home/Error");
            app.UseHsts();
        }

        app.UseHttpsRedirection();
        app.UseStaticFiles();
        app.UseRouting();

        // After UseRouting: the account policy is read from the selected endpoint's metadata.
        app.UseRateLimiter();

        app.UseIdentityServer();
        app.UseAuthorization();

        app.MapControllerRoute(
            name: "default",
            pattern: "{controller=Home}/{action=Index}/{id?}");

        return app;
    }

    public static async Task<WebApplication> InitializeAndMigrateIdentityDbAsync(
        this WebApplication app)
    {
        // Validates the settings (the seed accounts included) before migrating.
        await app.MigrateDatabaseAsync<ApplicationDbContext>();

        using var scope = app.Services.CreateScope();

        var initializer = scope.ServiceProvider
            .GetRequiredService<IDBInitializer>();
        await initializer.InitializesAsync();

        return app;
    }
}
