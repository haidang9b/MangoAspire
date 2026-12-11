using ChatAgent.App.Plugins;
using ChatAgent.App.Services;
using Mango.Core.Auth;
using Mango.Core.Domain;
using Mango.RestApis.Requests;
using Microsoft.SemanticKernel;
using Moq;
using Shouldly;

namespace ChatAgent.App.Tests.Plugins;

/// <summary>
/// REFACTOR-CONFIG-001: invoked through Semantic Kernel, as the agent invokes them, the plugins get
/// the invocation's token (SK fills a <see cref="CancellationToken"/> parameter itself and keeps it
/// out of the schema the model sees) and hand it to the Refit clients. A cancelled turn (customer
/// gone, turn deadline) therefore cancels its calls to other services too.
/// </summary>
public class PluginTokenTests
{
    [Fact]
    public async Task AddProductAsync_When_InvokedThroughTheKernel_Then_PassesTheInvocationTokenToTheCartApi()
    {
        // Arrange
        using var turn = new CancellationTokenSource();
        var cartApi = new Mock<ICartApi>();
        cartApi.Setup(api => api.AddToCartAsync(It.IsAny<AddToCartRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResultModel<bool>.Create(true));
        var (kernel, function) = Import(new CartPlugin(cartApi.Object, Mock.Of<ICurrentUserContext>()), "AddProductAsync");

        // Act
        var result = await function.InvokeAsync(
            kernel, new KernelArguments { ["productId"] = Guid.NewGuid(), ["quantity"] = 2 }, turn.Token);

        // Assert
        result.GetValue<bool>().ShouldBeTrue();
        cartApi.Verify(api => api.AddToCartAsync(It.IsAny<AddToCartRequestDto>(), turn.Token), Times.Once);
        function.Metadata.Parameters.Select(p => p.Name).ShouldBe(["productId", "quantity"]);
    }

    [Fact]
    public async Task GetCouponAsync_When_InvokedThroughTheKernel_Then_PassesTheInvocationTokenToTheCouponsApi()
    {
        // Arrange
        using var turn = new CancellationTokenSource();
        var couponsApi = new Mock<ICouponsApi>();
        couponsApi.Setup(api => api.GetCouponAsync("SAVE10", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResultModel<CouponResponseDto>.Create(null));
        var (kernel, function) = Import(new CouponsPlugin(couponsApi.Object), "GetCouponAsync");

        // Act
        await function.InvokeAsync(kernel, new KernelArguments { ["code"] = "SAVE10" }, turn.Token);

        // Assert
        couponsApi.Verify(api => api.GetCouponAsync("SAVE10", turn.Token), Times.Once);
        function.Metadata.Parameters.Select(p => p.Name).ShouldBe(["code"]);
    }

    /// <summary>Imports the plugin the way <c>AgentService</c> does and finds one of its functions.</summary>
    private static (Kernel Kernel, KernelFunction Function) Import(object plugin, string functionName)
    {
        var kernel = new Kernel();
        var imported = kernel.ImportPluginFromObject(plugin);
        // Exact: the tool authorizer and its catalogue key off this name (BUGHUNT-001).
        var function = imported.Single(f => f.Name == functionName);
        return (kernel, function);
    }
}
