using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpenTelemetry.Trace;

namespace Mango.Infrastructure.Outbox;

public static class OutboxExtensions
{
    /// <summary>
    /// Registers <see cref="IOutbox"/> over <typeparamref name="TDbContext"/> and the relay that
    /// publishes it. Also add <see cref="OutboxInterceptor"/> to the context's interceptors, call
    /// <see cref="ApplyOutboxConfiguration"/> in its <c>OnModelCreating</c>, and add a migration.
    /// Settings bind from the <c>Outbox</c> section (<see cref="OutboxOptions"/>).
    /// </summary>
    public static IServiceCollection AddOutbox<TDbContext>(this IServiceCollection services)
        where TDbContext : DbContext
    {
        services.AddOptions<OutboxOptions>()
            .BindConfiguration(OutboxOptions.SectionName)
            .Validate(
                options => options.IsValid(),
                "Invalid Outbox settings: counts and durations must be positive, RetryMaxDelay >= RetryBaseDelay, and ClaimDuration > PublishTimeout.")
            .ValidateOnStart();

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<OutboxSignal>();
        services.TryAddScoped<OutboxInterceptor>();

        services.AddScoped<IOutbox>(sp => new DbContextOutbox(
            sp.GetRequiredService<TDbContext>(),
            sp.GetRequiredService<TimeProvider>()));

        services.AddScoped<OutboxProcessor<TDbContext>>();
        services.AddHostedService<OutboxRelay<TDbContext>>();

        // The relay's span carries the enqueuing trace into the publish. With no listener on its
        // source it is never created, and every publish starts a new trace. Configure rather than
        // AddOpenTelemetry: the host (ServiceDefaults) decides whether the SDK runs at all.
        services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddSource(OutboxTelemetry.ActivitySourceName));

        return services;
    }

    public static void ApplyOutboxConfiguration(this ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfiguration(new OutboxMessageConfiguration());
    }
}
