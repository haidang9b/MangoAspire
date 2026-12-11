using EventBus.Events;
using System.Text.Json.Serialization;

namespace Mango.Events.Settings;

/// <summary>A store setting as replicated to the services that read it.</summary>
public record SettingData(string Key, string Value, string ValueType) : ISyncData
{
    [JsonIgnore]
    public string SyncKey => Key;
}
