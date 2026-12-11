using ChatAgent.App.Data.Enums;
using ChatAgent.App.Data.EntityTypeConfigurations;
using ChatAgent.App.Dtos;
using ChatAgent.App.Guards;
using ChatAgent.App.Guards.Authorization;
using ChatAgent.App.Guards.Grounding;
using ChatAgent.App.Guards.Input;
using ChatAgent.App.Guards.Interfaces;
using Microsoft.Extensions.Options;
using Microsoft.SemanticKernel.ChatCompletion;
using Microsoft.SemanticKernel.Connectors.AzureOpenAI;
using System.Runtime.CompilerServices;
using System.Text;

namespace ChatAgent.App.Services;

/// <summary>
/// Drives one customer turn: relevance check, agent run, answer verification, then
/// delivery.
/// </summary>
/// <remarks>
/// The answer is generated in full and verified before the first chunk leaves the service.
/// That costs a second or two of time-to-first-token and buys the guarantee that nothing
/// unverified is ever shown — there is no retraction path once text has been streamed to a
/// browser. The wire format is unchanged, so the SPA needs no modification.
/// </remarks>
public class AgentService : IAgentService
{
    /// <summary>
    /// Delivery chunk size. Small enough that the reply still renders progressively rather
    /// than appearing in one jump.
    /// </summary>
    private const int StreamChunkSize = 48;

    /// <summary>Metadata key under which the OpenAI connectors report why generation stopped.</summary>
    private const string FinishReasonKey = "FinishReason";

    private readonly Kernel _kernel;
    private readonly ICartPlugin _cartPlugin;
    private readonly IProductsPlugin _productsPlugin;
    private readonly ICouponsPlugin _couponsPlugin;
    private readonly ICheckoutPlugin _checkoutPlugin;
    private readonly IWebSearchPlugin _webSearchPlugin;
    private readonly IChatHistoryMemoryStorage _chatHistory;
    private readonly IRelevanceGuard _relevanceGuard;
    private readonly IResponseGuard _responseGuard;
    private readonly IGroundingContext _groundingContext;
    private readonly GroundingCaptureFilter _groundingFilter;
    private readonly ToolAuthorizationFilter _toolAuthorizationFilter;
    private readonly GuardOptions _guardOptions;
    private readonly ChatHistoryOptions _historyOptions;
    private readonly int _maxOutputTokens;
    private readonly IHostEnvironment _environment;
    private readonly ILogger<AgentService> _logger;

    public AgentService(
        Kernel kernel,
        ICartPlugin cartPlugin,
        IChatHistoryMemoryStorage chatHistory,
        IProductsPlugin productPlugin,
        ICouponsPlugin couponsPlugin,
        ICheckoutPlugin checkoutPlugin,
        IWebSearchPlugin webSearchPlugin,
        IRelevanceGuard relevanceGuard,
        IResponseGuard responseGuard,
        IGroundingContext groundingContext,
        GroundingCaptureFilter groundingFilter,
        ToolAuthorizationFilter toolAuthorizationFilter,
        IOptions<AIAgentConfiguration> options,
        IHostEnvironment environment,
        ILogger<AgentService> logger)
    {
        _environment = environment;
        _kernel = kernel;
        _cartPlugin = cartPlugin;
        _chatHistory = chatHistory;
        _productsPlugin = productPlugin;
        _couponsPlugin = couponsPlugin;
        _checkoutPlugin = checkoutPlugin;
        _webSearchPlugin = webSearchPlugin;
        _relevanceGuard = relevanceGuard;
        _responseGuard = responseGuard;
        _groundingContext = groundingContext;
        _groundingFilter = groundingFilter;
        _toolAuthorizationFilter = toolAuthorizationFilter;
        _guardOptions = options.Value.Guard;
        _historyOptions = options.Value.History;
        _maxOutputTokens = options.Value.MaxOutputTokens;
        _logger = logger;
    }

    public async IAsyncEnumerable<string> ChatStreamingAsync(
        string userId,
        PromptRequestDto promptRequest,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        // Everything that can fail happens here, outside the iterator, so error handling
        // is ordinary try/catch rather than something wrapped around a yield.
        var answer = await BuildVerifiedAnswerAsync(userId, promptRequest, cancellationToken);

        foreach (var chunk in SplitForDelivery(answer))
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return chunk;
        }
    }

    private async Task<string> BuildVerifiedAnswerAsync(
        string userId,
        PromptRequestDto promptRequest,
        CancellationToken cancellationToken)
    {
        var question = promptRequest.Content ?? string.Empty;
        var chatHistory = await _chatHistory.GetChatHistoryAsync(userId, cancellationToken);

        // The cached history is a plain list shared by every turn of this customer. The
        // per-customer concurrency limit normally keeps those turns apart, but that is
        // configuration, so every read, append and trim below happens under a lock on the
        // instance - and no lock is ever held across a model call.
        string[] recentTurns;
        lock (chatHistory)
        {
            recentTurns = [.. chatHistory.TakeLast(_guardOptions.HistoryLookback).Select(m => $"{m.Role}: {m.Content}")];
        }

        var verdict = await _relevanceGuard.EvaluateAsync(question, recentTurns, cancellationToken);

        // Persisted after validation but regardless of the verdict, so the transcript still
        // reflects what the customer actually asked — including questions that were turned away —
        // without an oversized or control-character payload ever reaching the column. A turned-away
        // question is marked Blocked, which keeps it out of the prompt after a cold reload too.
        var storedQuestion = PromptFormatValidator.Truncate(question, _guardOptions.MaxStoredMessageChars);
        await _chatHistory.SaveMessageAsync(
            userId,
            ChatMessageRole.User,
            storedQuestion,
            verdict.Allowed ? null : ReviewVerdictKind.Blocked,
            cancellationToken);

        if (!verdict.Allowed)
        {
            _logger.LogInformation(
                "Relevance guard blocked a question as {Category} ({Rules}): {Reason}",
                verdict.Category, string.Join(", ", verdict.RuleIds), verdict.Reason);

            var refusal = verdict.Category switch
            {
                GuardCategory.OffTopic => _guardOptions.OffTopicMessage,
                GuardCategory.Malformed => _guardOptions.MalformedMessage,
                _ => _guardOptions.BlockedMessage,
            };

            // The agent is never invoked, so no tools run and no tokens are spent on it.
            // Both turns still go into history so the conversation stays coherent, but the
            // question is marked: a blocked injection must not reach the tool-enabled model as
            // history on the next turn, so later prompts carry a placeholder instead of its text.
            lock (chatHistory)
            {
                chatHistory.Add(ChatHistoryWindow.BlockedUserMessage(storedQuestion));
                chatHistory.AddAssistantMessage(refusal);
                ChatHistoryWindow.TrimToRecent(chatHistory, _historyOptions.MaxCachedMessages);
            }

            // Not cancellable: the refusal is already in the cached history, and the database
            // must match it even if the customer has gone.
            await _chatHistory.SaveMessageAsync(userId, ChatMessageRole.Assistant, refusal, reviewVerdict: null, CancellationToken.None);

            return refusal;
        }

        // A bounded copy, never the cached instance. Automatic function calling appends the
        // assistant tool_calls message and each tool result to whatever history it is given,
        // and this one is cached across turns. Letting it accumulate that bookkeeping would grow
        // every prompt without bound, and a failure part-way through invocation would strand a
        // tool_calls message with no matching tool result — a shape Azure OpenAI rejects,
        // poisoning every later turn for that user until the entry left the cache. The window
        // also caps the input tokens of the turn. The cache holds the stored (truncated) text,
        // the same as the database, so a reload changes nothing.
        ChatHistory prompt;
        lock (chatHistory)
        {
            chatHistory.AddUserMessage(storedQuestion);
            prompt = ChatHistoryWindow.ForPrompt(
                chatHistory, _historyOptions.PromptTurns, _historyOptions.PromptCharBudget);
        }

        // The turn's own deadline. Without it the only cancellation is the client disconnecting,
        // so a wedged model call holds the request open for as long as the browser tab stays open.
        using var turnCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        turnCts.CancelAfter(TimeSpan.FromSeconds(_guardOptions.TurnTimeoutSeconds));

        string answer;
        ReviewVerdictKind? reviewKind = null;
        try
        {
            var draft = await GenerateDraftAsync(prompt, turnCts.Token);

            if (draft is null)
            {
                // Cut off at the output cap, or no text at all: nothing to verify, so the
                // customer gets the fallback rather than a blank or half-finished answer.
                answer = _guardOptions.UnverifiedMessage;
            }
            else
            {
                var review = await _responseGuard.ReviewAsync(
                    question, draft, _groundingContext.Snapshot(), turnCts.Token);

                answer = review.Content;
                reviewKind = review.Kind;

                _logger.Log(
                    review.Kind == ReviewVerdictKind.Approved ? LogLevel.Information : LogLevel.Warning,
                    "Response guard returned {Kind} for user {UserId} ({Rules}): {Reason}",
                    review.Kind, userId, string.Join(", ", review.RuleIds), review.Reason);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // A real client disconnect. Distinguished from the timeout below by the filter
            // keying off the original token rather than the linked one.
            throw;
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning(
                "Turn for user {UserId} exceeded the {Seconds}s budget.",
                userId, _guardOptions.TurnTimeoutSeconds);

            answer = _guardOptions.TimeoutMessage;
        }
        catch (Exception ex)
        {
            // The in-memory history already holds the user turn; leaving it without a
            // matching assistant turn would desync it from the database for as long as the
            // conversation stays cached.
            _logger.LogError(ex, "Failed to produce an answer for user {UserId}.", userId);

            // Outside Development this is the same text the response guard uses when it
            // rejects an answer, which makes an infrastructure failure indistinguishable
            // from a refusal. Locally, surface the actual exception — the alternative is
            // guessing from a generic apology.
            answer = _environment.IsDevelopment()
                ? $"{_guardOptions.UnverifiedMessage}\n\n[dev] {ex.GetType().Name}: {ex.Message}"
                : _guardOptions.UnverifiedMessage;
        }

        // Store what the customer was actually shown, not the pre-verification draft, so
        // the next turn reasons from the same text the customer saw. The verdict travels with
        // it: without that, an approved answer and a guard-rejected fallback are indistinguishable
        // in the transcript, which is exactly the distinction an audit needs. Cached at the
        // column width, like the database row, so memory stays bounded and a reload matches.
        var storedAnswer = PromptFormatValidator.Truncate(answer, ChatMessageConfiguration.MaxContentLength);

        lock (chatHistory)
        {
            chatHistory.AddAssistantMessage(storedAnswer);
            ChatHistoryWindow.TrimToRecent(chatHistory, _historyOptions.MaxCachedMessages);
        }

        // Not cancellable, for the same reason: the answer is in the cached history already, so a
        // customer closing the widget now must not leave the database a turn behind the cache.
        await _chatHistory.SaveMessageAsync(userId, ChatMessageRole.Assistant, storedAnswer, reviewKind, CancellationToken.None);

        return answer;
    }

    /// <returns>
    /// The draft, or null when it cannot be used: the model stopped at the output cap, or sent
    /// no text at all.
    /// </returns>
    private async Task<string?> GenerateDraftAsync(ChatHistory chatHistory, CancellationToken cancellationToken)
    {
        // Cloned per request: plugins are scoped, and the filter captures this request's
        // tool results only.
        var scopedKernel = _kernel.Clone();

        scopedKernel.ImportPluginFromObject(_productsPlugin);
        scopedKernel.ImportPluginFromObject(_cartPlugin);
        scopedKernel.ImportPluginFromObject(_couponsPlugin);
        scopedKernel.ImportPluginFromObject(_checkoutPlugin);
        scopedKernel.ImportPluginFromObject(_webSearchPlugin);

        // Two filters with different jobs, and the distinction is the point. The grounding filter
        // runs next() first and records what came back; the authorization filter runs before
        // next() and can decline to call it at all, which is the only way to stop a write.
        scopedKernel.AutoFunctionInvocationFilters.Add(_groundingFilter);
        scopedKernel.FunctionInvocationFilters.Add(_toolAuthorizationFilter);

        var settings = new AzureOpenAIPromptExecutionSettings
        {
            FunctionChoiceBehavior = FunctionChoiceBehavior.Auto(),
        };

        if (_maxOutputTokens > 0)
        {
            // Sent as max_completion_tokens: reasoning deployments such as gpt-5.x reject
            // max_tokens (the reason GuardChatClient sends no settings at all), and current chat
            // deployments accept the newer name. SKEXP0010: the switch is still marked
            // experimental in Semantic Kernel 1.78, and it is the only way to choose the newer
            // parameter through these settings, so the diagnostic is suppressed here.
            settings.MaxTokens = _maxOutputTokens;
#pragma warning disable SKEXP0010
            settings.SetNewMaxCompletionTokensEnabled = true;
#pragma warning restore SKEXP0010
        }

        var chatService = scopedKernel.GetRequiredService<IChatCompletionService>();

        // Inside the turn budget rather than alongside it, so a hung draft fails while there is
        // still time to fall back rather than taking the whole turn down with it.
        using var draftCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        draftCts.CancelAfter(TimeSpan.FromSeconds(_guardOptions.DraftTimeoutSeconds));

        var response = await chatService.GetChatMessageContentAsync(
            chatHistory,
            settings,
            scopedKernel,
            draftCts.Token);

        // A draft cut off at the output cap is not something to verify and ship, and on a
        // reasoning deployment the cap can go entirely on reasoning, leaving no text at all.
        // The Azure OpenAI connector reports the stop cause under FinishReason ("Length").
        var finishReason = response.Metadata is { } metadata && metadata.TryGetValue(FinishReasonKey, out var value)
            ? value?.ToString()
            : null;

        if (string.Equals(finishReason, "length", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(response.Content))
        {
            _logger.LogWarning(
                "Draft unusable (finish reason {FinishReason}, {Chars} chars); answering with the fallback. " +
                "If this repeats, raise AIAgent:MaxOutputTokens (currently {MaxOutputTokens}).",
                finishReason ?? "(none)", response.Content?.Length ?? 0, _maxOutputTokens);

            return null;
        }

        return response.Content;
    }

    /// <summary>
    /// Cuts the verified answer into delivery-sized pieces on whitespace, so the widget
    /// still fills in progressively and words are never split across chunks.
    /// </summary>
    private static IEnumerable<string> SplitForDelivery(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            yield break;
        }

        var buffer = new StringBuilder();

        foreach (var token in Tokenize(text))
        {
            buffer.Append(token);

            if (buffer.Length >= StreamChunkSize)
            {
                yield return buffer.ToString();
                buffer.Clear();
            }
        }

        if (buffer.Length > 0)
        {
            yield return buffer.ToString();
        }
    }

    /// <summary>Splits into words with their trailing whitespace attached.</summary>
    private static IEnumerable<string> Tokenize(string text)
    {
        var start = 0;

        for (var i = 0; i < text.Length; i++)
        {
            if (!char.IsWhiteSpace(text[i]))
            {
                continue;
            }

            // Absorb the whole whitespace run so newlines survive intact.
            var end = i;
            while (end < text.Length && char.IsWhiteSpace(text[end]))
            {
                end++;
            }

            yield return text[start..end];
            start = end;
            i = end - 1;
        }

        if (start < text.Length)
        {
            yield return text[start..];
        }
    }
}
