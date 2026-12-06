using ChatAgent.App.Plugins;
using ChatAgent.App.Services;
using Mango.Core.Auth;
using Mango.Core.Domain;
using Mango.RestApis.Requests;
using Moq;
using Shouldly;

namespace ChatAgent.App.Tests.Plugins;

/// <summary>
/// REFACTOR-CONFIG-001: the plugins hand the kernel function's token to the Refit clients, so a turn
/// that is cancelled (customer gone, turn deadline) also cancels its calls to other services.
/// </summary>
public class PluginTokenTests
{
    [Fact]
    public async Task AddProductAsync_When_GivenTheInvocationToken_Then_PassesItToTheCartApi()
    {
        // Arrange
        using var turn = new CancellationTokenSource();
        var cartApi = new Mock<ICartApi>();
        cartApi.Setup(api => api.AddToCartAsync(It.IsAny<AddToCartRequestDto>(), turn.Token))
            .ReturnsAsync(ResultModel<bool>.Create(true));
        var plugin = new CartPlugin(cartApi.Object, Mock.Of<ICurrentUserContext>());

        // Act
        var added = await plugin.AddProductAsync(Guid.NewGuid(), 2, turn.Token);

        // Assert
        added.ShouldBeTrue();
        cartApi.Verify(api => api.AddToCartAsync(It.IsAny<AddToCartRequestDto>(), turn.Token), Times.Once);
    }

    [Fact]
    public async Task GetCouponAsync_When_GivenTheInvocationToken_Then_PassesItToTheCouponsApi()
    {
        // Arrange
        using var turn = new CancellationTokenSource();
        var couponsApi = new Mock<ICouponsApi>();
        couponsApi.Setup(api => api.GetCouponAsync("SAVE10", turn.Token))
            .ReturnsAsync(ResultModel<CouponResponseDto>.Create(null));
        var plugin = new CouponsPlugin(couponsApi.Object);

        // Act
        await plugin.GetCouponAsync("SAVE10", turn.Token);

        // Assert
        couponsApi.Verify(api => api.GetCouponAsync("SAVE10", turn.Token), Times.Once);
    }
}
