using ChatAgent.App.Services;
using Microsoft.SemanticKernel.ChatCompletion;
using Shouldly;

namespace ChatAgent.App.Tests.Services;

public class ChatHistoryWindowTests
{
    // No trailing full stop: Labels strips the '.' padding.
    private const string SystemPrompt = "You are Mango AI";

    /// <summary>System message, <paramref name="turns"/> numbered turns, then the new question.</summary>
    private static ChatHistory Conversation(int turns, string question = "new question", int messageLength = 0)
    {
        var history = new ChatHistory();
        history.AddSystemMessage(SystemPrompt);

        for (var i = 1; i <= turns; i++)
        {
            history.AddUserMessage(Pad($"q{i}", messageLength));
            history.AddAssistantMessage(Pad($"a{i}", messageLength));
        }

        history.AddUserMessage(question);
        return history;
    }

    private static string Pad(string text, int length) => length <= text.Length ? text : text.PadRight(length, '.');

    private static string[] Labels(ChatHistory history)
        => [.. history.Select(m => (m.Content ?? string.Empty).TrimEnd('.'))];

    [Fact]
    public void ForPrompt_When_ConversationExceedsTheTurnLimit_Then_KeepsOnlyTheMostRecentTurns()
    {
        // Arrange
        var history = Conversation(turns: 10);

        // Act
        var prompt = ChatHistoryWindow.ForPrompt(history, maxTurns: 2, charBudget: 10_000);

        // Assert
        Labels(prompt).ShouldBe([SystemPrompt, "q9", "a9", "q10", "a10", "new question"]);
        prompt[0].Role.ShouldBe(AuthorRole.System);
    }

    [Fact]
    public void ForPrompt_When_EarlierMessagesExceedTheCharBudget_Then_DropsTheOldestFirst()
    {
        // Arrange
        var history = Conversation(turns: 4, messageLength: 100);

        // Act
        var prompt = ChatHistoryWindow.ForPrompt(history, maxTurns: 10, charBudget: 250);

        // Assert
        // Two 100-character messages fit in 250; a third would not.
        Labels(prompt).ShouldBe([SystemPrompt, "q4", "a4", "new question"]);
    }

    [Fact]
    public void ForPrompt_When_TheLatestEarlierMessageAloneExceedsTheBudget_Then_SendsNoEarlierMessages()
    {
        // Arrange
        var history = new ChatHistory();
        history.AddSystemMessage(SystemPrompt);
        history.AddUserMessage("short");
        history.AddAssistantMessage(new string('x', 500));
        history.AddUserMessage("new question");

        // Act
        var prompt = ChatHistoryWindow.ForPrompt(history, maxTurns: 6, charBudget: 100);

        // Assert
        // The window stays contiguous: "short" fits, but it is older than the message that did not.
        Labels(prompt).ShouldBe([SystemPrompt, "new question"]);
    }

    [Fact]
    public void ForPrompt_When_TheNewMessageIsLongerThanTheBudget_Then_ItIsStillSent()
    {
        // Arrange
        var question = new string('q', 2_000);
        var history = Conversation(turns: 1, question: question);

        // Act
        var prompt = ChatHistoryWindow.ForPrompt(history, maxTurns: 6, charBudget: 10);

        // Assert
        // Sent whole, and it does not use up the budget: "q1" and "a1" still fit in 10 characters.
        prompt[^1].Content.ShouldBe(question);
        Labels(prompt).ShouldBe([SystemPrompt, "q1", "a1", question]);
    }

    [Fact]
    public void ForPrompt_When_TheModelAppendsToThePrompt_Then_TheSourceHistoryIsUnchanged()
    {
        // Arrange
        var history = Conversation(turns: 2);
        var before = history.Count;

        // Act
        var prompt = ChatHistoryWindow.ForPrompt(history, maxTurns: 6, charBudget: 10_000);
        prompt.AddAssistantMessage("[tool_calls bookkeeping]");

        // Assert
        prompt.ShouldNotBeSameAs(history);
        history.Count.ShouldBe(before);
    }

    [Fact]
    public void TrimToRecent_When_HistoryExceedsTheLimit_Then_DropsTheOldestAndKeepsTheSystemMessage()
    {
        // Arrange
        var history = Conversation(turns: 5);

        // Act
        ChatHistoryWindow.TrimToRecent(history, maxMessages: 4);

        // Assert
        Labels(history).ShouldBe([SystemPrompt, "a4", "q5", "a5", "new question"]);
    }

    [Fact]
    public void TrimToRecent_When_HistoryIsWithinTheLimit_Then_LeavesItUnchanged()
    {
        // Arrange
        var history = Conversation(turns: 1);

        // Act
        ChatHistoryWindow.TrimToRecent(history, maxMessages: 12);

        // Assert
        Labels(history).ShouldBe([SystemPrompt, "q1", "a1", "new question"]);
    }
}
