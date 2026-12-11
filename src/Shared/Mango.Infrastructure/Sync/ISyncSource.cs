using EventBus.Events;

namespace Mango.Infrastructure.Sync;

/// <summary>
/// An entity that other services replicate. Every tracked save of it publishes a
/// <see cref="SyncEvent{TData}"/> with its full state, through the outbox and in the same save.
/// </summary>
/// <remarks>
/// Call <see cref="SyncSourceModelExtensions.ApplySyncSourceConfiguration"/> in the context's
/// <c>OnModelCreating</c> and add <see cref="SyncInterceptor"/> to its interceptors.
/// </remarks>
public interface ISyncSource<TData> where TData : class, ISyncData
{
    /// <summary>The row's change counter. The framework sets it; never change it by hand.</summary>
    long Revision { get; set; }

    /// <summary>A soft delete: <c>Remove()</c> sets it instead of deleting the row.</summary>
    bool IsDeleted { get; set; }

    /// <summary>The row's current state, as consumers receive it.</summary>
    TData ToSyncData();
}

/// <summary>What the model configuration and the interceptor need to know about <see cref="ISyncSource{TData}"/>.</summary>
internal static class SyncSource
{
    internal const string RevisionProperty = nameof(ISyncSource<ISyncData>.Revision);

    internal const string IsDeletedProperty = nameof(ISyncSource<ISyncData>.IsDeleted);

    /// <summary>The <c>TData</c> that <paramref name="clrType"/> syncs, or <see langword="null"/> when it is not a sync source.</summary>
    internal static Type? FindDataType(Type clrType)
        => clrType.GetInterfaces()
            .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ISyncSource<>))
            ?.GetGenericArguments()[0];
}
