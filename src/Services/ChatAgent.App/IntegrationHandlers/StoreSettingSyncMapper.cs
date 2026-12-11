using ChatAgent.App.Data.Entities;
using Mango.Events.Settings;
using Mango.Infrastructure.Sync;

namespace ChatAgent.App.IntegrationHandlers;

/// <summary>
/// Copies a Products.API store setting onto the local replica. Settings are not indexed for
/// retrieval, so there is nothing else to stage.
/// </summary>
public class StoreSettingSyncMapper : ISyncMapper<SettingData, StoreSetting>
{
    public Task ApplyAsync(SettingData data, StoreSetting replica, bool isNew, CancellationToken cancellationToken)
    {
        replica.Value = data.Value;
        replica.ValueType = data.ValueType;
        return Task.CompletedTask;
    }
}
