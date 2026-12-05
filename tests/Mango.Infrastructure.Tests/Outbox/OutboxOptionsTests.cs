using Microsoft.Extensions.Configuration;

namespace Mango.Infrastructure.Tests.Outbox;

public class OutboxOptionsTests
{
    [Fact]
    public void AddOutbox_When_DefaultSettings_Then_PassValidation()
    {
        // Arrange
        using var provider = BuildProvider([]);

        // Act
        var options = provider.GetRequiredService<IOptions<OutboxOptions>>().Value;

        // Assert
        options.ClaimDuration.ShouldBeGreaterThan(options.PublishTimeout);
    }

    [Theory]
    [InlineData("Outbox:BatchSize", "0")]
    [InlineData("Outbox:MaxAttempts", "0")]
    [InlineData("Outbox:PollInterval", "00:00:00")]
    [InlineData("Outbox:ClaimDuration", "00:01:00")]
    [InlineData("Outbox:RetryMaxDelay", "00:00:00.5")]
    [InlineData("Outbox:FailedContentRetention", "00:00:00")]
    public void AddOutbox_When_SettingWouldBreakTheRelay_Then_FailsValidation(string key, string value)
    {
        // Arrange - e.g. a zero batch made the relay spin; a claim shorter than the 2-minute publish
        // timeout let a second relay publish the same row.
        using var provider = BuildProvider(new() { [key] = value });

        // Act & Assert
        Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IOptions<OutboxOptions>>().Value);
    }

    private static ServiceProvider BuildProvider(Dictionary<string, string?> settings)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        services.AddDbContext<OutboxTestDbContext>(options => options.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        services.AddOutbox<OutboxTestDbContext>();
        return services.BuildServiceProvider();
    }
}
