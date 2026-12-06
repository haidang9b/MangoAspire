using Mango.Core.Auth;
using Mango.Core.Hosting;
using Mango.Infrastructure.Behaviors;
using Mango.Infrastructure.Extensions;
using Mango.Infrastructure.Interceptors;
using Mango.Infrastructure.ProcessedMessages;
using Mediator.Extensions;

namespace Coupons.API.Extensions;

public static class IServiceCollectionExtensions
{
    public static IServiceCollection AddServices(this IServiceCollection services, IConfiguration configuration)
    {
        // Add services to the container.
        // Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
        services.AddOpenApi();

        services.AddPostgresDbContext<CouponDbContext>(
            configuration.GetConnectionString(ResourceNames.Databases.Coupons)
                ?? throw new ArgumentNullException(ResourceNames.Databases.Coupons),
            doMoreDbContextOptionsConfigure: (sp, options) =>
            {
                options.AddInterceptors(
                    sp.GetRequiredService<PerformanceInterceptor>());
            });

        services.AddScoped<PerformanceInterceptor>();

        services.AddMediator(typeof(Program).Assembly);
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(LoggingBehavior<,>));
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(TxBehavior<,>));
        // Inside the transaction: a handled OrderCancelledEvent is recorded with the use it gave back.
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(IdentifiedBehavior<,>));

        services.AddProcessedMessages<CouponDbContext>();


        services.AddValidatorsFromAssembly(typeof(Program).Assembly);

        services.AddEndpointsApiExplorer();

        services.AddGlobalExceptionHandler();

        services.AddDocumentApi("Coupons API", "v1", "Coupons API");

        services.AddMangoJwtAuthentication(configuration, ApiAudiences.Coupons);

        return services;

    }
}
