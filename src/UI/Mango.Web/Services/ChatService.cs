using Mango.Core.Pagination;
using Mango.Web.Models;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Mango.Web.Services;

public class ChatService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _httpClient;

    public ChatService(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async IAsyncEnumerable<PromptResponse> SendPromptAsync(
        PromptRequest promptRequest,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/chat")
        {
            Content = JsonContent.Create(promptRequest)
        };


        var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

        if (response.StatusCode == HttpStatusCode.ServiceUnavailable && await IsChatDisabledAsync(response))
        {
            throw new ChatDisabledException();
        }

        response.EnsureSuccessStatusCode();

        // The endpoint streams newline-delimited JSON, one PromptResponse per line.
        // ReadFromJsonAsAsyncEnumerable cannot be used here: it expects a single JSON
        // array, which does not surface an item until the array closes.
        var stream = await response.Content.ReadAsStreamAsync();
        using var reader = new StreamReader(stream);

        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var item = JsonSerializer.Deserialize<PromptResponse>(line, JsonOptions);
            if (item != null)
            {
                yield return item;
            }
        }
    }

    // A 503 only means "chat is off" when the problem body says so; a gateway 503 has no such code.
    private static async Task<bool> IsChatDisabledAsync(HttpResponseMessage response)
    {
        try
        {
            using var problem = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
            return problem.RootElement.ValueKind == JsonValueKind.Object
                && problem.RootElement.EnumerateObject().Any(p =>
                    string.Equals(p.Name, "code", StringComparison.OrdinalIgnoreCase)
                    && p.Value.ValueKind == JsonValueKind.String
                    && p.Value.GetString() == "chat_disabled");
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public async Task<PaginatedItems<ChatHistoryMessage>> GetChatHistoryAsync(int pageSize = 10, int pageIndex = 1)
    {
        var response = await _httpClient.GetAsync($"/api/chat-histories?pageSize={pageSize}&pageIndex={pageIndex}");
        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<PaginatedItems<ChatHistoryMessage>>();
        return result ?? new PaginatedItems<ChatHistoryMessage>(pageIndex, pageSize, 0, new List<ChatHistoryMessage>());
    }
}
