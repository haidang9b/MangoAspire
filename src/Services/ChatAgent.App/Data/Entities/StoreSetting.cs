using Mango.Infrastructure.Sync;

namespace ChatAgent.App.Data.Entities;

/// <summary>
/// Local read-model of a Products.API store setting, kept in step by the sync framework
/// (<see cref="IntegrationHandlers.StoreSettingSyncMapper"/>). Never written to by this service.
/// </summary>
public class StoreSetting : ISyncReplica<string>
{
    /// <summary>The setting key, e.g. <c>chat.enabled</c>.</summary>
    public string Id { get; set; } = "";
    public string Value { get; set; } = "";
    public string ValueType { get; set; } = "";

    /// <inheritdoc />
    public Guid? SourceEpoch { get; set; }

    /// <inheritdoc />
    public long? SourceRevision { get; set; }

    /// <inheritdoc cref="Product.IsDeleted"/>
    public bool IsDeleted { get; set; }
}
