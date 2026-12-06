using Microsoft.SemanticKernel.ChatCompletion;

namespace ChatAgent.App.Services;

/// <summary>
/// Keeps conversation history bounded: what reaches the model each turn, and what stays cached.
/// </summary>
public static class ChatHistoryWindow
{
    /// <summary>
    /// Builds the history for one model call: the system messages, the most recent earlier
    /// messages that fit inside both limits, then the message being answered.
    /// </summary>
    /// <param name="history">The conversation; its last message is the one being answered.</param>
    /// <param name="maxTurns">Earlier turns to send; each turn is two messages.</param>
    /// <param name="charBudget">Most characters of earlier messages to send.</param>
    /// <returns>
    /// A new instance, never <paramref name="history"/> itself. Automatic function calling appends
    /// its tool bookkeeping to whatever history it is given, so handing over the cached instance
    /// would grow it every turn.
    /// </returns>
    /// <remarks>
    /// Earlier messages are taken newest first and the walk stops at the first one that does not
    /// fit, so the window is always a contiguous run of the latest conversation rather than a
    /// selection with gaps in it.
    /// </remarks>
    public static ChatHistory ForPrompt(ChatHistory history, int maxTurns, int charBudget)
    {
        var prompt = new ChatHistory();
        prompt.AddRange(history.Where(m => m.Role == AuthorRole.System));

        var conversation = history.Where(m => m.Role != AuthorRole.System).ToList();
        if (conversation.Count == 0)
        {
            return prompt;
        }

        var maxMessages = Math.Max(0, maxTurns) * 2;
        var earlier = new List<ChatMessageContent>();
        var used = 0;

        for (var i = conversation.Count - 2; i >= 0 && earlier.Count < maxMessages; i--)
        {
            var length = conversation[i].Content?.Length ?? 0;
            if (used + length > charBudget)
            {
                break;
            }

            used += length;
            earlier.Add(conversation[i]);
        }

        earlier.Reverse();
        prompt.AddRange(earlier);
        prompt.Add(conversation[^1]);

        return prompt;
    }

    /// <summary>
    /// Drops the oldest non-system messages until at most <paramref name="maxMessages"/> remain.
    /// System messages are always kept.
    /// </summary>
    public static void TrimToRecent(ChatHistory history, int maxMessages)
    {
        var excess = history.Count(m => m.Role != AuthorRole.System) - Math.Max(0, maxMessages);

        for (var i = 0; i < history.Count && excess > 0;)
        {
            if (history[i].Role == AuthorRole.System)
            {
                i++;
                continue;
            }

            history.RemoveAt(i);
            excess--;
        }
    }
}
