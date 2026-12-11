using Mango.Infrastructure.Extensions;
using Mango.ServiceDefaults;
using OpenIdentity.App.Routes;

namespace OpenIdentity.App.Extensions;

public static class WebApplicationExtensions
{
    public static WebApplication UseOpenIdentityPipeline(this WebApplication app)
    {
        app.MapDefaultEndpoints();

        if (app.Environment.IsDevelopment())
        {
            app.UseDeveloperExceptionPage();
        }
        else
        {
            app.UseExceptionHandler("/Home/Error");
            app.UseHsts();
        }

        app.UseHttpsRedirection();
        app.UseStaticFiles();

        app.UseCors("spa");

        app.UseRouting();

        // After UseRouting: the account policy is read from the selected endpoint's metadata.
        app.UseRateLimiter();

        app.UseAuthentication();
        app.UseAuthorization();

        app.MapControllerRoute(
            name: "default",
            pattern: "{controller=Home}/{action=Index}/{id?}");

        // -------------------------------------------------------
        //  Minimal APIs for Management (Admin Only)
        // -------------------------------------------------------
        app.MapGroup("/api")
           .RequireAuthorization(new AuthorizeAttribute { Roles = "Admin" })
           .MapClientsApi()
           .MapResourcesApi()
           .MapRolesApi();

        return app;
    }

    public static async Task<WebApplication> InitializeOpenIdentityDatabaseAsync(this WebApplication app)
    {
        // Validates the settings (seed accounts and clients) before migrating, then seeds.
        await app.MigrateDatabaseAsync<ApplicationDbContext>();

        using (var scope = app.Services.CreateScope())
        {
            var initializer = scope.ServiceProvider.GetRequiredService<IDbInitializer>();
            // Seeding runs before Run, where ApplicationStopping cannot fire yet: nothing to cancel with.
            await initializer.InitializeAsync(CancellationToken.None);
        }

        return app;
    }
}
