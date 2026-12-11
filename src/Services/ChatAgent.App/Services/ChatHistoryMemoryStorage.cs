using ChatAgent.App.Data.Entities;
using ChatAgent.App.Data.Enums;
using ChatAgent.App.Data.EntityTypeConfigurations;
using ChatAgent.App.Guards;
using ChatAgent.App.Guards.Input;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Internal;
using Microsoft.Extensions.Options;
using Microsoft.SemanticKernel.ChatCompletion;

namespace ChatAgent.App.Services;

/// <summary>
/// Per-customer conversation history, cached in memory and persisted to the database.
/// </summary>
/// <remarks>
/// <para>
/// The cache is bounded twice: by conversation count (<see cref="ChatHistoryOptions.CacheSizeLimit"/>)
/// and by idle time (<see cref="ChatHistoryOptions.CacheSlidingExpirationMinutes"/>). Each cached
/// conversation is trimmed to the prompt window, on load here and after each turn by
/// <c>AgentService</c>. Every message is persisted as it is appended, so an evicted or refused
/// entry costs a reload on the next turn (two queries: a count and one page) and loses nothing.
/// </para>
/// <para>
/// An <see cref="IMemoryCache"/> rather than <c>HybridCache</c>: HybridCache hands out copies of
/// mutable values, and the agent appends to the cached <see cref="ChatHistory"/> in place. And its
/// own instance rather than the shared one, because a size limit on the shared cache would make every
/// other entry written there - HybridCache's L1 included - declare a size or throw.
/// </para>
/// </remarks>
public sealed class ChatHistoryMemoryStorage : IChatHistoryMemoryStorage, IDisposable
{
    private readonly MemoryCache _chatHistoryCache;
    private readonly MemoryCacheEntryOptions _entryOptions;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly string _systemMessage;
    private readonly int _messagesToLoad;
    private readonly SemaphoreSlim _loadLock = new(1, 1);

    /// <param name="timeProvider">
    /// Drives the sliding expiration; the system clock when not given. Optional so tests can move
    /// time without waiting for it.
    /// </param>
    public ChatHistoryMemoryStorage(
        IServiceScopeFactory scopeFactory,
        IOptions<AIAgentConfiguration> config,
        TimeProvider? timeProvider = null)
    {
        _scopeFactory = scopeFactory;
        _systemMessage = config.Value.SystemMessage;

        var history = config.Value.History;
        _messagesToLoad = history.MaxCachedMessages;

        _chatHistoryCache = new MemoryCache(new MemoryCacheOptions
        {
            SizeLimit = Math.Max(0, history.CacheSizeLimit),
            Clock = timeProvider is null ? null : new TimeProviderClock(timeProvider),
        });

        _entryOptions = new MemoryCacheEntryOptions
        {
            // Counted in conversations: each is already capped at the prompt window.
            Size = 1,
            SlidingExpiration = TimeSpan.FromMinutes(Math.Max(1, history.CacheSlidingExpirationMinutes)),
        };
    }

    public async Task<ChatHistory> GetChatHistoryAsync(string userId, CancellationToken cancellationToken)
    {
        // Check if already cached
        if (_chatHistoryCache.TryGetValue(userId, out ChatHistory? cachedHistory) && cachedHistory is not null)
            return cachedHistory;

        // Use lock to prevent multiple simultaneous loads for the same user
        await _loadLock.WaitAsync(cancellationToken);
        try
        {
            // Double-check after acquiring lock
            if (_chatHistoryCache.TryGetValue(userId, out cachedHistory) && cachedHistory is not null)
                return cachedHistory;

            // Load from database
            var chatHistory = new ChatHistory();
            chatHistory.AddSystemMessage(_systemMessage);

            // Create scope to resolve scoped repository
            using var scope = _scopeFactory.CreateScope();
            var repository = scope.ServiceProvider.GetRequiredService<IChatHistoryRepository>();

            // The same window the cache keeps; nothing older is ever sent to the model.
            var result = await repository.GetRecentMessagesAsync(userId, _messagesToLoad, 1, cancellationToken);

            foreach (var message in result.Data)
            {
                // A question the relevance guard blocked stays out of the prompt after a reload too.
                if (message.Role == ChatMessageRole.User && message.ReviewVerdict == ReviewVerdictKind.Blocked)
                    chatHistory.Add(ChatHistoryWindow.BlockedUserMessage(message.Content));
                else if (message.Role == ChatMessageRole.User)
                    chatHistory.AddUserMessage(message.Content);
                else if (message.Role == ChatMessageRole.Assistant)
                    chatHistory.AddAssistantMessage(message.Content);
            }

            // The repository may return more than the window (a page is at least one row and at most
            // 100, and a stub need not honour the size), so the window is enforced here.
            ChatHistoryWindow.TrimToRecent(chatHistory, _messagesToLoad);

            // A full cache refuses the entry rather than growing; the history is still returned,
            // and the next turn reloads it from the database.
            _chatHistoryCache.Set(userId, chatHistory, _entryOptions);
            return chatHistory;
        }
        finally
        {
            _loadLock.Release();
        }
    }

    public async Task SaveMessageAsync(
        string userId,
        ChatMessageRole role,
        string content,
        ReviewVerdictKind? reviewVerdict,
        CancellationToken cancellationToken)
    {
        var message = new ChatMessage
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Role = role,
            // Last line of defence on the column width. Customer messages are already bounded by
            // the input guard, but an assistant answer is whatever the model produced.
            Content = PromptFormatValidator.Truncate(content, ChatMessageConfiguration.MaxContentLength),
            ReviewVerdict = reviewVerdict,
            CreatedAt = DateTime.UtcNow
        };

        // Create scope to resolve scoped repository
        using var scope = _scopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IChatHistoryRepository>();
        await repository.AddMessageAsync(message, cancellationToken);
    }

    public async Task ClearHistoryAsync(string userId, CancellationToken cancellationToken)
    {
        // Create scope to resolve scoped repository
        using var scope = _scopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IChatHistoryRepository>();
        await repository.ClearHistoryAsync(userId, cancellationToken);
        _chatHistoryCache.Remove(userId);
    }

    public void Dispose()
    {
        _chatHistoryCache.Dispose();
        _loadLock.Dispose();
    }

    /// <summary>
    /// Adapts <see cref="TimeProvider"/> to the clock abstraction <see cref="MemoryCache"/> reads.
    /// </summary>
    private sealed class TimeProviderClock(TimeProvider timeProvider) : ISystemClock
    {
        public DateTimeOffset UtcNow => timeProvider.GetUtcNow();
    }
}
