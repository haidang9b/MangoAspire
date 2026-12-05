namespace ChatAgent.App.Configurations;

/// <summary>
/// Bounds on conversation history: how much of it reaches the model each turn, and how much of it
/// stays in memory between turns.
/// </summary>
/// <remarks>
/// The database is the source of truth - every message is persisted as it is appended - so
/// everything here bounds a copy. Dropping a cached conversation costs a reload on its next turn
/// (two queries: a count and one page of <c>chat_messages</c>), never data.
/// </remarks>
public class ChatHistoryOptions
{
    /// <summary>
    /// Earlier turns (a customer message and its reply) sent to the model with each new message.
    /// </summary>
    public int PromptTurns { get; set; } = 6;

    /// <summary>
    /// Most characters of earlier conversation sent with each new message, newest kept first.
    /// About 3,000 tokens of English at roughly four characters a token. The new message itself is
    /// always sent and does not count against it.
    /// </summary>
    public int PromptCharBudget { get; set; } = 12000;

    /// <summary>
    /// Conversations kept in memory at once. A conversation past the limit is served straight from
    /// the database, and the cache compacts in the background - dropping about 5% of its
    /// entries, least recently used first - to make room. <c>0</c> (or less) never caches.
    /// </summary>
    public int CacheSizeLimit { get; set; } = 1000;

    /// <summary>Minutes a cached conversation survives without a turn.</summary>
    public int CacheSlidingExpirationMinutes { get; set; } = 30;

    /// <summary>
    /// Messages kept per cached conversation, and loaded on a cold start. Nothing older than the
    /// prompt window is ever sent, so nothing older is worth keeping.
    /// </summary>
    public int MaxCachedMessages => PromptTurns * 2;
}
