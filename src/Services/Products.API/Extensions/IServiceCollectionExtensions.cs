using Mango.Core.Auth;
using Mango.Core.Hosting;
using Mango.Infrastructure.Behaviors;
using Mango.Infrastructure.Extensions;
using Mango.Infrastructure.Interceptors;
using Mango.Infrastructure.Outbox;
using Mango.Infrastructure.ProcessedMessages;
using Mango.Infrastructure.Sync;
using Mediator.Extensions;
using Microsoft.EntityFrameworkCore;

namespace Products.API.Extensions;

public static class IServiceCollectionExtensions
{
    public static IServiceCollection AddServices(this IServiceCollection services, IConfiguration configuration)
    {
        // Add services to the container.
        // Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
        services.AddOpenApi();

        services.AddCacheManager();

        services.AddPostgresDbContext<ProductDbContext>(
            configuration.GetConnectionString(ResourceNames.Databases.Products)
                ?? throw new ArgumentNullException(ResourceNames.Databases.Products),
            doMoreDbContextOptionsConfigure: (sp, options) =>
            {
                // SyncInterceptor before OutboxInterceptor, so the sync rows it adds wake the relay.
                options.AddInterceptors(
                    sp.GetRequiredService<PerformanceInterceptor>(),
                    sp.GetRequiredService<SyncInterceptor>(),
                    sp.GetRequiredService<OutboxInterceptor>());
            });

        services.AddScoped<PerformanceInterceptor>();

        // Stock events are written to the outbox in the stock transaction and published after commit.
        services.AddOutbox<ProductDbContext>();

        // Every save of a product or catalog type writes its SyncEvent to the outbox in the same save.
        services.AddSyncSource<ProductDbContext>();

        // Drops the old Debezium slot and publications once, after the migrations.
        services.AddHostedService<DebeziumCleanupService>();

        services.AddMediator(typeof(Program).Assembly);
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(LoggingBehavior<,>));
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(TxBehavior<,>));
        // Inside the transaction, so the processed-message row commits with the command's changes.
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(IdentifiedBehavior<,>));

        services.AddProcessedMessages<ProductDbContext>();

        services.AddValidatorsFromAssembly(typeof(Program).Assembly);

        services.AddEndpointsApiExplorer();

        services.AddGlobalExceptionHandler();

        services.AddDocumentApi("Products API", "v1", "Products API");

        services.AddMangoJwtAuthentication(configuration, ApiAudiences.Products);

        return services;
    }
}
