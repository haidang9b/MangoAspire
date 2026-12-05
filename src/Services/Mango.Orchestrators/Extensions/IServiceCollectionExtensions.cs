using Mango.Core.Options;
using Mango.Infrastructure.Behaviors;
using Mango.Infrastructure.Extensions;
using Mango.Infrastructure.Interceptors;
using Mango.Infrastructure.Outbox;
using Mango.Orchestrators.Data;
using Mediator.Abstractions;
using Mediator.Extensions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace Mango.Orchestrators.Extensions;

public static class IServiceCollectionExtensions
{
    extension(IServiceCollection services)
    {
        public IServiceCollection AddServices(IConfiguration configuration)
        {
            // Add services to the container.
            // Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
            services.AddOpenApi();

            services.AddPostgresDbContext<SagaDbContext>(
                configuration.GetConnectionString("sagaorchestratorsdb")
                    ?? throw new ArgumentNullException("sagaorchestratorsdb"),
                doMoreDbContextOptionsConfigure: (sp, options) =>
                {
                    options.AddInterceptors(
                        sp.GetRequiredService<PerformanceInterceptor>(),
                        sp.GetRequiredService<OutboxInterceptor>());
                });

            services.AddScoped<PerformanceInterceptor>();

            // Saga commands are written to the outbox in the same SaveChangesAsync as the saga
            // state and published after commit.
            services.AddOutbox<SagaDbContext>();

            // Compensates sagas stuck waiting for a reply (REL-SAGA-002). Settings: SagaTimeout section.
            services.AddOptions<SagaTimeoutOptions>()
                .BindConfiguration(SagaTimeoutOptions.SectionName)
                .Validate(options => options.IsValid(), "Invalid SagaTimeout settings: Timeout, SweepInterval and BatchSize must be positive.")
                .ValidateOnStart();
            services.AddHostedService<SagaTimeoutSweeper>();

            services.AddMediator(typeof(Program).Assembly);
            services.AddTransient(typeof(IPipelineBehavior<,>), typeof(LoggingBehavior<,>));
            services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
            services.AddTransient(typeof(IPipelineBehavior<,>), typeof(TxBehavior<,>));


            services.AddValidatorsFromAssembly(typeof(Program).Assembly);

            services.AddEndpointsApiExplorer();

            services.AddGlobalExceptionHandler();

            services.AddCurrentUserContext();

            var serviceUrls = configuration.GetSection(ServiceUrlsOptions.SectionName).Get<ServiceUrlsOptions>()
                ?? new ServiceUrlsOptions();

            services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    options.Authority = serviceUrls.IdentityApp;
                    options.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidateAudience = false
                    };
                });

            services.AddAuthorization(options =>
            {
                options.AddPolicy("ApiScope", policy =>
                {
                    policy.RequireAuthenticatedUser();
                    // Duende emits one claim per scope; OpenIddict emits a single
                    // space-delimited scope claim. Accept both formats.
                    policy.RequireAssertion(context => context.User.FindAll("scope")
                        .SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                        .Contains("mango"));
                });

                options.AddAdminPolicy();
            });
            return services;
        }
    }

}
