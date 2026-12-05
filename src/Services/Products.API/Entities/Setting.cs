namespace Products.API.Entities;

/// <summary>
/// A store-wide setting: a typed key/value pair edited on the admin settings page.
/// New keys arrive with a migration, never from the UI.
/// </summary>
public class Setting
{
    public required string Key { get; set; }

    /// <summary>Always text, normalised for <see cref="ValueType"/>.</summary>
    public required string Value { get; set; }

    public SettingValueType ValueType { get; set; }
}
