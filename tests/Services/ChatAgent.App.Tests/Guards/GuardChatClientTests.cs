using ChatAgent.App.Configurations;
using ChatAgent.App.Guards;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using Shouldly;

namespace ChatAgent.App.Tests.Guards;

/// <summary>
/// Pins the null/empty contract both guards build <see cref="GuardOptions.FailOpen"/> on: null
/// only for an unavailable model, a string for every reply.
/// </summary>
public class GuardChatClientTests
{
    private sealed class StubChatService(
        Func<CancellationToken, Task<IReadOnlyList<ChatMessageContent>>> reply) : IChatCompletionService
    {
        public IReadOnlyDictionary<string, object?> Attributes { get; } = new Dictionary<string, object?>();

        public Task<IReadOnlyList<ChatMessageContent>> GetChatMessageContentsAsync(
            ChatHistory chatHistory,
            PromptExecutionSettings? executionSettings = null,
            Kernel? kernel = null,
            CancellationToken cancellationToken = default)
            => reply(cancellationToken);

        public IAsyncEnumerable<StreamingChatMessageContent> GetStreamingChatMessageContentsAsync(
            ChatHistory chatHistory,
            PromptExecutionSettings? executionSettings = null,
            Kernel? kernel = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private static GuardChatClient CreateClient(IChatCompletionService chatService, int timeoutSeconds = 15)
    {
        var builder = Kernel.CreateBuilder();
        builder.Services.AddSingleton(chatService);

        var configuration = new AIAgentConfiguration
        {
            Guard = new GuardOptions { GuardTimeoutSeconds = timeoutSeconds },
        };

        return new GuardChatClient(builder.Build(), Options.Create(configuration), NullLogger<GuardChatClient>.Instance);
    }

    private static Task<IReadOnlyList<ChatMessageContent>> Reply(string? content)
        => Task.FromResult<IReadOnlyList<ChatMessageContent>>([new ChatMessageContent(AuthorRole.Assistant, content)]);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task CompleteAsync_When_CallSucceedsWithNoContent_Then_ReturnsAStringNotNull(string? content)
    {
        // Arrange
        var client = CreateClient(new StubChatService(_ => Reply(content)));

        // Act
        var raw = await client.CompleteAsync("system", "user", CancellationToken.None);

        // Assert
        raw.ShouldNotBeNull();
        raw.Trim().ShouldBeEmpty();
    }

    [Fact]
    public async Task CompleteAsync_When_CallFails_Then_ReturnsNull()
    {
        // Arrange
        var client = CreateClient(new StubChatService(_ => throw new HttpRequestException("503")));

        // Act
        var raw = await client.CompleteAsync("system", "user", CancellationToken.None);

        // Assert
        raw.ShouldBeNull();
    }

    [Fact]
    public async Task CompleteAsync_When_CallTimesOut_Then_ReturnsNull()
    {
        // Arrange
        var client = CreateClient(
            new StubChatService(async ct =>
            {
                await Task.Delay(Timeout.Infinite, ct);
                return [];
            }),
            timeoutSeconds: 0);

        // Act
        var raw = await client.CompleteAsync("system", "user", CancellationToken.None);

        // Assert
        raw.ShouldBeNull();
    }
}
