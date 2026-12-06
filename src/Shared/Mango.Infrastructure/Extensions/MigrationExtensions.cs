using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Mango.Infrastructure.Extensions;

public static class MigrationExtensions
{
    extension(IHost host)
    {
        /// <summary>
        /// Applies <typeparamref name="TDbContext"/>'s pending migrations: the one migration routine
        /// every service calls from its <c>Program.cs</c>, before <c>Run</c>.
        /// </summary>
        /// <remarks>
        /// Runs the host's startup validation (every <c>ValidateOnStart</c> registration) first. The
        /// host would run it anyway, but only in <c>Run</c>, after this has migrated and the service
        /// has seeded; a missing setting must stop the service before it touches its database.
        /// The host validates again when it starts, which reads the options already cached.
        /// </remarks>
        public async Task MigrateDatabaseAsync<TDbContext>()
            where TDbContext : DbContext
        {
            var stopping = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;

            if (host.Services.GetService<IAsyncStartupValidator>() is { } startupValidator)
            {
                await startupValidator.ValidateAsync(stopping);
            }

            await using var scope = host.Services.CreateAsyncScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<TDbContext>();
            await dbContext.Database.MigrateAsync(stopping);
        }
    }
}
