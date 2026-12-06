using Mango.Core.Auth;
using Mango.Core.Hosting;
using Mango.Infrastructure.Behaviors;
using Mango.Infrastructure.Extensions;
using Mango.Infrastructure.Interceptors;
using Mango.Infrastructure.Outbox;
using Mango.Infrastructure.ProcessedMessages;
using Mediator.Extensions;
using Microsoft.EntityFrameworkCore;
using Orders.API.Behaviours;

namespace Orders.API.Extensions;

public static class IServiceCollectionExtensions
{
    public static IServiceCollection AddServices(this IServiceCollection services, IConfiguration configuration)
    {
        // Add services to the container.
        services.AddOpenApi();

        services.AddPostgresDbContext<OrdersDbContext>(
            configuration.GetConnectionString(ResourceNames.Databases.Orders)
                ?? throw new ArgumentNullException(ResourceNames.Databases.Orders),
            doMoreDbContextOptionsConfigure: (sp, options) =>
            {
                options.AddInterceptors(
                    sp.GetRequiredService<PerformanceInterceptor>(),
                    sp.GetRequiredService<OutboxInterceptor>());
            });

        services.AddScoped<PerformanceInterceptor>();

        services.AddMediator(typeof(Program).Assembly);
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(LoggingBehavior<,>));
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(TransactionBehavior<,>));
        // Inside the transaction, so the processed-message row commits with the command's changes.
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(IdentifiedBehavior<,>));

        services.AddProcessedMessages<OrdersDbContext>();

        // Order events are written to the outbox in the order's transaction and published after commit.
        services.AddOutbox<OrdersDbContext>();

        services.AddValidatorsFromAssembly(typeof(Program).Assembly);

        services.AddEndpointsApiExplorer();

        services.AddGlobalExceptionHandler();

        services.AddDocumentApi("Orders API", "v1", "Orders API");

        services.AddCurrentUserContext();

        services.AddMangoJwtAuthentication(configuration, ApiAudiences.Orders);

        return services;
    }
}
