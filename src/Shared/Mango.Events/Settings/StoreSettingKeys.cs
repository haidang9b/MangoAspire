namespace Mango.Events.Settings;

/// <summary>
/// Keys of the settings that cross services, shared by the publisher (Products.API) and its consumers.
/// </summary>
public static class StoreSettingKeys
{
    /// <summary>Whether chat with the AI assistant is on.</summary>
    public const string ChatEnabled = "chat.enabled";
}
