using Mango.Events.Settings;

namespace Products.API.Entities;

/// <summary>
/// Keys of the settings this service seeds and reads.
/// </summary>
public static class SettingKeys
{
    /// <summary>Products with stock strictly below this are low on stock.</summary>
    public const string ReorderThreshold = "inventory.reorder_threshold";

    /// <summary>Whether chat with the AI assistant is on; synced to ChatAgent.App.</summary>
    public const string ChatEnabled = StoreSettingKeys.ChatEnabled;

    /// <summary>The seeded threshold, also used when the setting is missing or unparsable.</summary>
    public const int DefaultReorderThreshold = 10;
}
