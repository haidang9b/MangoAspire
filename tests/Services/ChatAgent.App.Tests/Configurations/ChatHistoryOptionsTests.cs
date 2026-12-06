using ChatAgent.App.Configurations;
using Shouldly;

namespace ChatAgent.App.Tests.Configurations;

/// <summary>
/// Pins the limits decided for SEC-CHAT-001 (specs/chat-limits, OQ-3 to OQ-5), so changing one is
/// a visible decision rather than a silent edit.
/// </summary>
public class ChatHistoryOptionsTests
{
    [Fact]
    public void Defaults_When_HistoryIsNotConfigured_Then_MatchTheDecidedLimits()
    {
        // Arrange
        var configuration = new AIAgentConfiguration();

        // Act
        var history = configuration.History;

        // Assert
        history.PromptTurns.ShouldBe(6);
        history.PromptCharBudget.ShouldBe(12_000);
        history.CacheSizeLimit.ShouldBe(1_000);
        history.CacheSlidingExpirationMinutes.ShouldBe(30);
        history.MaxCachedMessages.ShouldBe(12);
        configuration.MaxOutputTokens.ShouldBe(4_096);
    }
}
