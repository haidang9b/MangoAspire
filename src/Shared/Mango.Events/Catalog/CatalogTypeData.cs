using EventBus.Events;
using System.Text.Json.Serialization;

namespace Mango.Events.Catalog;

/// <summary>A catalog type as replicated to the services that read it.</summary>
public record CatalogTypeData(int Id, string Type) : ISyncData
{
    [JsonIgnore]
    public string SyncKey => Id.ToString();
}
