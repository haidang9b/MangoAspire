using Mango.Infrastructure.Extensions;
using Mango.ServiceDefaults;
using ShoppingCart.API.Routes;

namespace ShoppingCart.API.Extensions;

public static class WebApplicationExtensions
{
    extension(WebApplication app)
    {
        public WebApplication UseApiPipeline()
        {
            app.UseGlobalExceptionHandler();

            if (app.Environment.IsDevelopment())
            {
                app.UseSwagger();
                app.UseSwaggerUI(options =>
                {
                    options.SwaggerEndpoint("/swagger/v1/swagger.json", "Shopping Cart API");
                    options.RoutePrefix = "swagger";
                });
            }

            app.UseHttpsRedirection();

            // UseAuthentication was missing and UseAuthorization appeared twice. Order matters:
            // CurrentUserContextMiddleware reads HttpContext.User, so it has to run last.
            app.UseAuthentication();
            app.UseAuthorization();
            app.UseCurrentUserContext();

            app.MapDefaultEndpoints();
            app.MapCartApi();

            return app;
        }

        /// <summary>Validates the settings, then migrates the database (shared routine).</summary>
        public async Task<WebApplication> MigrateDatabaseAsync()
        {
            await app.MigrateDatabaseAsync<ShoppingCartDbContext>();
            return app;
        }
    }
}
