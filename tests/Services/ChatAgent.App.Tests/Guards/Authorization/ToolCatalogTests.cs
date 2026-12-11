using ChatAgent.App.Configurations;
using ChatAgent.App.Guards.Authorization;
using ChatAgent.App.Plugins;
using Microsoft.SemanticKernel;
using Shouldly;
using System.Runtime.CompilerServices;

namespace ChatAgent.App.Tests.Guards.Authorization;

/// <summary>
/// Keeps the hand-maintained catalogue honest against the plugins it describes.
/// </summary>
/// <remarks>
/// A new tool that nobody adds to <see cref="ToolCatalog"/> would skip authorization silently and
/// would be invisible to the answer fact checker's internal-leak rule. Importing the plugin
/// classes turns that maintenance risk into a failing test.
/// </remarks>
public class ToolCatalogTests
{
    private static readonly Type[] PluginTypes =
    [
        typeof(CartPlugin),
        typeof(CheckoutPlugin),
        typeof(CouponsPlugin),
        typeof(ProductsPlugin),
        typeof(WebSearchPlugin),
    ];

    /// <summary>
    /// The names the model calls, found the way <c>AgentService</c> registers the plugins.
    /// </summary>
    /// <remarks>
    /// BUGHUNT-001: not the method names. Semantic Kernel drops an "Async" suffix unless the
    /// attribute names the function, so a reflection-based list matched the catalogue while every
    /// runtime name differed from it and no write tool was ever authorized. Importing only reads the
    /// <see cref="KernelFunctionAttribute"/> methods, so uninitialised instances will do.
    /// </remarks>
    private static IEnumerable<string> DiscoverKernelFunctions()
        => PluginTypes
            .SelectMany(t => new Kernel().ImportPluginFromObject(RuntimeHelpers.GetUninitializedObject(t)))
            .Select(f => f.Name);

    [Fact]
    public void AllFunctionNames_When_ComparedToThePlugins_Then_ContainsEveryKernelFunction()
    {
        var missing = DiscoverKernelFunctions()
            .Where(name => !ToolCatalog.AllFunctionNames.Contains(name))
            .ToList();

        missing.ShouldBeEmpty(
            $"These [KernelFunction] methods are not in ToolCatalog.AllFunctionNames: {string.Join(", ", missing)}");
    }

    [Fact]
    public void AllFunctionNames_When_ComparedToThePlugins_Then_ListsNothingThatNoLongerExists()
    {
        var discovered = DiscoverKernelFunctions().ToHashSet(StringComparer.OrdinalIgnoreCase);

        var stale = ToolCatalog.AllFunctionNames.Where(name => !discovered.Contains(name)).ToList();

        stale.ShouldBeEmpty(
            $"ToolCatalog.AllFunctionNames lists functions that no plugin exposes: {string.Join(", ", stale)}");
    }

    [Fact]
    public void WriteFunctions_When_Listed_Then_AreAllRealFunctions()
    {
        var discovered = DiscoverKernelFunctions().ToHashSet(StringComparer.OrdinalIgnoreCase);

        ToolCatalog.WriteFunctions.ShouldAllBe(name => discovered.Contains(name));
    }

    [Theory]
    [InlineData("AddProductAsync")]
    [InlineData("ApplyCouponAsync")]
    [InlineData("RemoveCouponAsync")]
    public void IsWrite_When_FunctionChangesState_Then_IsTrue(string functionName)
        => ToolCatalog.IsWrite(functionName).ShouldBeTrue();

    [Theory]
    [InlineData("SearchProductsAsync")]
    [InlineData("GetAllProductsAsync")]
    [InlineData("SearchStoreInfoAsync")]
    // Only tells the customer to check out themselves; it places no order (BUGHUNT-001).
    [InlineData("CheckoutAsync")]
    [InlineData(null)]
    public void IsWrite_When_FunctionOnlyReads_Then_IsFalse(string? functionName)
        => ToolCatalog.IsWrite(functionName).ShouldBeFalse();

    [Fact]
    public void EnabledWriteTools_When_NotConfigured_Then_EnableEveryWriteFunction()
    {
        // Arrange - BUGHUNT-001: a write tool missing from the default kill switch is refused on
        // every call, which is how checkout stopped working once authorization started running.
        var enabled = new ToolAuthorizationOptions().EffectiveEnabledWriteTools;

        // Act
        var disabled = ToolCatalog.WriteFunctions
            .Where(name => !enabled.Contains(name, StringComparer.OrdinalIgnoreCase))
            .ToList();

        // Assert
        disabled.ShouldBeEmpty(
            $"These write tools are refused unless configured: {string.Join(", ", disabled)}");
    }
}
