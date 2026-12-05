using ChatAgent.App.Configurations;
using ChatAgent.App.Guards.Input;
using Microsoft.Extensions.Options;
using Microsoft.SemanticKernel.ChatCompletion;
using System.Text.Json;

namespace ChatAgent.App.Guards;

/// <summary>
/// Minimal chat helper shared by both guards: one system prompt, one user message, one
/// JSON reply.
/// </summary>
/// <remarks>
/// Execution settings are left at their defaults on purpose. Reasoning deployments such as
/// gpt-5.x reject <c>temperature</c> and rename <c>max_tokens</c>, so setting either would
/// make the guards fail on exactly the models most likely to be configured here.
/// </remarks>
public class GuardChatClient
{
    /// <summary>
    /// Service key for an optional second chat deployment dedicated to guard calls,
    /// registered when <c>AIAgent:Guard:ModelId</c> differs from the main model.
    /// </summary>
    public const string GuardServiceKey = "guard";

    private readonly Kernel _kernel;
    private readonly GuardOptions _options;
    private readonly ILogger<GuardChatClient> _logger;

    public GuardChatClient(Kernel kernel, IOptions<AIAgentConfiguration> options, ILogger<GuardChatClient> logger)
    {
        _kernel = kernel;
        _options = options.Value.Guard;
        _logger = logger;
    }

    /// <returns>
    /// The model's raw reply, or null only if the call failed or timed out. A successful call
    /// always returns a string, empty if the model sent no content.
    /// </returns>
    /// <remarks>
    /// <para>Virtual so guard behaviour can be tested without a live deployment.</para>
    /// <para>
    /// The null/empty distinction carries <see cref="GuardOptions.FailOpen"/>: null means "the
    /// model is unavailable", which is the one case fail-open covers. An empty reply came from a
    /// model that answered, and an attacker can ask for one ("reply with a single space"), so the
    /// guards treat it as an unusable verdict.
    /// </para>
    /// </remarks>
    public virtual async Task<string?> CompleteAsync(
        string systemPrompt,
        string userPrompt,
        CancellationToken cancellationToken)
    {
        // A guard is a small, fast call sitting on the customer's critical path, so it gets its
        // own budget rather than inheriting the turn's. Timing out here lands on the existing
        // "no usable verdict" path, so it needs no new branch in either guard.
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(_options.GuardTimeoutSeconds));

        try
        {
            var chatService = ResolveChatService();

            var history = new ChatHistory();
            history.AddSystemMessage(systemPrompt);
            history.AddUserMessage(userPrompt);

            // No kernel passed: guards must never be able to invoke tools themselves.
            var response = await chatService.GetChatMessageContentAsync(
                history,
                executionSettings: null,
                kernel: null,
                cancellationToken: timeoutCts.Token);

            return response.Content ?? string.Empty;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The caller gave up, or the client disconnected. Not ours to swallow.
            throw;
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("Guard model call timed out after {Seconds}s.", _options.GuardTimeoutSeconds);
            return null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Guard model call failed.");
            return null;
        }
    }

    private IChatCompletionService ResolveChatService()
    {
        var guardService = _kernel.Services.GetKeyedService<IChatCompletionService>(GuardServiceKey);
        return guardService ?? _kernel.GetRequiredService<IChatCompletionService>();
    }

    /// <summary>
    /// Pulls a JSON object out of a model reply. Models wrap JSON in prose or code fences
    /// often enough that parsing the raw string alone is not reliable.
    /// </summary>
    public static JsonElement? ExtractJson(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var start = raw.IndexOf('{');
        var end = raw.LastIndexOf('}');

        if (start < 0 || end <= start)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(raw[start..(end + 1)]);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// A string property of an extracted verdict, or null when the verdict, the property or a
    /// string value is missing - rather than throwing on a malformed reply and failing the turn.
    /// </summary>
    public static string? ReadString(JsonElement? json, string property)
        => json is { ValueKind: JsonValueKind.Object } verdict
            && verdict.TryGetProperty(property, out var element)
            && element.ValueKind == JsonValueKind.String
                ? element.GetString()
                : null;

    /// <summary>Longest model-written value a guard puts in a log line.</summary>
    public const int MaxLoggedValueChars = 64;

    /// <summary>
    /// A model-written value cut down for a log line. The model's output can be steered by
    /// customer text, so it is never logged at full length.
    /// </summary>
    public static string ForLog(string? value)
        => value is null ? "(none)" : PromptFormatValidator.Truncate(value, MaxLoggedValueChars);
}
