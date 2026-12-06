using Mango.Infrastructure.Extensions;
using Mango.Orchestrators.Data;
using Mango.Orchestrators.Routes;
using Mango.ServiceDefaults;

namespace Mango.Orchestrators.Extensions;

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

            app.UseAuthentication();
            app.UseAuthorization();
            app.UseCurrentUserContext();

            app.MapDefaultEndpoints();
            app.MapCheckoutHealthApi();
            return app;
        }

        /// <summary>Validates the settings, then migrates the database (shared routine).</summary>
        public async Task<WebApplication> MigrateDatabaseAsync()
        {
            await app.MigrateDatabaseAsync<SagaDbContext>();
            return app;
        }
    }
}
