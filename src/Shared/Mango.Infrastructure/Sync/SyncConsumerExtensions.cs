using EventBus.Abstractions;
using EventBus.Events;
using EventBus.RabbitMQ;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Mango.Infrastructure.Sync;

public static class SyncConsumerExtensions
{
    /// <summary>
    /// Replicates <typeparamref name="TData"/>, published by the source service bound to
    /// <paramref name="fromExchange"/>, into <typeparamref name="TReplica"/> rows of
    /// <typeparamref name="TDbContext"/>. Subscribes
    /// <see cref="SyncEventHandler{TData, TReplica, TKey, TMapper, TDbContext}"/> to
    /// <see cref="SyncEvent{TData}"/>, registers <typeparamref name="TMapper"/> (scoped), and adds the type
    /// to the snapshot request <see cref="SyncSnapshotRequester"/> sends each time this service starts
    /// consuming.
    /// </summary>
    /// <remarks>
    /// The source must list this service's exchange in its <c>AddSyncSource(...)</c>, so that it
    /// receives the request.
    /// </remarks>
    public static IEventBusBuilder AddSync<TData, TReplica, TKey, TMapper, TDbContext>(this IEventBusBuilder builder, string fromExchange)
        where TData : class, ISyncData
        where TReplica : class, ISyncReplica<TKey>, new()
        where TKey : IParsable<TKey>
        where TMapper : class, ISyncMapper<TData, TReplica>
        where TDbContext : DbContext
    {
        builder.AddSubscription<SyncEvent<TData>, SyncEventHandler<TData, TReplica, TKey, TMapper, TDbContext>>(fromExchange);
        builder.Services.TryAddScoped<TMapper>();

        // One requester per service, asking for every type its AddSync calls added.
        builder.Services.Configure<SyncSnapshotRequestOptions>(o => o.DataTypes.Add(typeof(TData).Name));
        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.AddHostedService<SyncSnapshotRequester>();

        return builder;
    }
}
