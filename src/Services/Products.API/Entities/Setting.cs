using Mango.Events.Settings;
using Mango.Infrastructure.Sync;

namespace Products.API.Entities;

/// <summary>
/// A store-wide setting: a typed key/value pair edited on the admin settings page.
/// New keys arrive with a migration, never from the UI.
/// </summary>
public class Setting : ISyncSource<SettingData>
{
    public required string Key { get; set; }

    /// <summary>Always text, normalised for <see cref="ValueType"/>.</summary>
    public required string Value { get; set; }

    public SettingValueType ValueType { get; set; }

    /// <inheritdoc />
    public long Revision { get; set; }

    /// <inheritdoc />
    public bool IsDeleted { get; set; }

    /// <inheritdoc />
    public SettingData ToSyncData() => new(Key, Value, ValueType.ToString());
}
