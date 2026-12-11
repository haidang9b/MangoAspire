using ChatAgent.App.Configurations;
using Microsoft.Extensions.Configuration;
using Shouldly;

namespace ChatAgent.App.Tests.Configurations;

/// <summary>
/// BUGHUNT-001: <see cref="ToolAuthorizationOptions.EnabledWriteTools"/> is the operator's kill
/// switch. The configuration binder adds configured array items to a non-empty default instead of
/// replacing it, so a default list in the initializer could never be narrowed from configuration.
/// </summary>
public class ToolAuthorizationOptionsTests
{
    [Fact]
    public void Bind_When_EnabledWriteToolsIsConfigured_Then_OnlyTheConfiguredToolsAreEnabled()
    {
        // Arrange - an operator turns everything off except applying coupons.
        var options = new ToolAuthorizationOptions();
        var configuration = Configuration(new() { ["EnabledWriteTools:0"] = "ApplyCouponAsync" });

        // Act
        configuration.Bind(options);

        // Assert
        options.EffectiveEnabledWriteTools.ShouldBe(["ApplyCouponAsync"]);
    }

    [Fact]
    public void Bind_When_EnabledWriteToolsIsNotConfigured_Then_TheDefaultsAreEnabled()
    {
        // Arrange
        var options = new ToolAuthorizationOptions();
        var configuration = Configuration(new() { ["MaxQuantityPerAdd"] = "5" });

        // Act
        configuration.Bind(options);

        // Assert
        options.EffectiveEnabledWriteTools.ShouldBe(ToolAuthorizationOptions.DefaultEnabledWriteTools);
    }

    private static IConfiguration Configuration(Dictionary<string, string?> values)
        => new ConfigurationBuilder().AddInMemoryCollection(values).Build();
}
