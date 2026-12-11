using EventBus.Abstractions;
using EventBus.Events;
using EventBus.RabbitMQ;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Mango.Infrastructure.Sync;

public static class SyncSourceExtensions
{
    /// <summary>
    /// Registers the source side of data sync for <typeparamref name="TDbContext"/>:
    /// <see cref="SyncInterceptor"/>, <see cref="SyncEpochCache"/> and <see cref="ISyncOutbox"/>.
    /// Also add <see cref="SyncInterceptor"/> to the context's interceptors <b>before</b>
    /// <c>OutboxInterceptor</c> (so the relay is woken for sync rows), call
    /// <see cref="SyncSourceModelExtensions.ApplySyncSourceConfiguration"/> in its
    /// <c>OnModelCreating</c>, and add a migration that inserts the <c>sync_epoch</c> row.
    /// Requires <c>AddOutbox&lt;TDbContext&gt;()</c>.
    /// </summary>
    public static IServiceCollection AddSyncSource<TDbContext>(this IServiceCollection services)
        where TDbContext : DbContext
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<SyncEpochCache>();
        services.TryAddScoped<SyncInterceptor>();

        services.TryAddScoped<ISyncOutbox>(sp => new DbContextSyncOutbox(
            sp.GetRequiredService<TDbContext>(),
            sp.GetRequiredService<SyncEpochCache>(),
            sp.GetRequiredService<TimeProvider>()));

        return services;
    }

    /// <summary>
    /// Registers <see cref="ISyncSource{TData}"/> publishing as above, plus the snapshot publisher, and
    /// subscribes <see cref="SyncSnapshotRequestedEventHandler{TDbContext}"/> to
    /// <see cref="SyncSnapshotRequestedEvent"/> from each of <paramref name="consumerExchanges"/>, the
    /// exchanges of the services that replicate this context's data.
    /// </summary>
    public static IEventBusBuilder AddSyncSource<TDbContext>(this IEventBusBuilder builder, params string[] consumerExchanges)
        where TDbContext : DbContext
    {
        builder.Services.AddSyncSource<TDbContext>();
        builder.Services.AddScoped<ISyncSnapshotPublisher<TDbContext>>(sp => new SyncSnapshotPublisher<TDbContext>(
            sp.GetRequiredService<TDbContext>(),
            sp.GetRequiredService<SyncEpochCache>(),
            sp.GetRequiredService<TimeProvider>()));

        foreach (var exchange in consumerExchanges)
        {
            builder.AddSubscription<SyncSnapshotRequestedEvent, SyncSnapshotRequestedEventHandler<TDbContext>>(exchange);
        }

        return builder;
    }
}
