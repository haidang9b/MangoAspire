using ChatAgent.App.Configurations;
using ChatAgent.App.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Shouldly;

namespace ChatAgent.App.Tests.Configurations;

/// <summary>
/// REFACTOR-CONFIG-001: ChatAgent's model settings are validated when the host starts. A blank
/// <c>AIAgent:ModelId</c> used to stop registration with Semantic Kernel's
/// <c>ArgumentException (Parameter 'deploymentName')</c>; a blank <c>ApiUrl</c> or <c>ApiKey</c> failed
/// every model call. Nothing contacts the endpoint.
/// </summary>
public class AIAgentConfigurationValidationTests
{
    [Theory]
    [InlineData("AIAgent:ModelId", null)]
    [InlineData("AIAgent:ModelId", "")]
    [InlineData("AIAgent:ApiKey", null)]
    [InlineData("AIAgent:ApiKey", "")]
    [InlineData("AIAgent:ApiUrl", null)]
    [InlineData("AIAgent:ApiUrl", "")]
    [InlineData("AIAgent:ApiUrl", "openai.test")]
    [InlineData("AIAgent:ApiUrl", "ftp://openai.test")]
    public async Task AddServices_When_AModelSettingIsMissingOrMalformed_Then_RegistersAndStartThrowsNamingTheKey(string key, string? value)
    {
        // Arrange & Act - registration itself no longer throws.
        using var host = BuildHost(new() { [key] = value });

        // Act
        var exception = await Should.ThrowAsync<OptionsValidationException>(() => host.StartAsync());

        // Assert
        exception.Message.ShouldContain(key);
    }

    [Fact]
    public async Task ValidateAsync_When_TheEndpointHostDoesNotResolve_Then_TheModelSettingsPass()
    {
        // Arrange - like the dev machine: every setting present, the endpoint unreachable.
        using var host = BuildHost(new() { ["AIAgent:ApiUrl"] = "https://mango-model.invalid" });

        // Act
        await host.Services.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(CancellationToken.None);

        // Assert
        host.Services.GetRequiredService<IOptions<AIAgentConfiguration>>().Value.ApiUrl
            .ShouldBe("https://mango-model.invalid");
    }

    private static IHost BuildHost(Dictionary<string, string?> overrides)
    {
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:chatagentdb"] = "Host=localhost;Database=chatagentdb",
            ["AIAgent:ApiUrl"] = "https://openai.test",
            ["AIAgent:ApiKey"] = "unused",
            ["AIAgent:ModelId"] = "unused",
        };
        foreach (var (key, value) in overrides)
        {
            // null means the key is absent, as in a file that does not set it.
            if (value is null)
            {
                settings.Remove(key);
            }
            else
            {
                settings[key] = value;
            }
        }

        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Services.AddServices(builder.Configuration);
        return builder.Build();
    }
}
