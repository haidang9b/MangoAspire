using EventBus.Events;
using System.Text.Json.Serialization;

namespace Mango.Events.Catalog;

/// <summary>A product as replicated to the services that read it.</summary>
public record ProductData(
    Guid Id,
    string Name,
    decimal Price,
    string Description,
    string CategoryName,
    string ImageUrl,
    int? CatalogTypeId,
    int AvailableStock) : ISyncData
{
    [JsonIgnore]
    public string SyncKey => Id.ToString();
}
