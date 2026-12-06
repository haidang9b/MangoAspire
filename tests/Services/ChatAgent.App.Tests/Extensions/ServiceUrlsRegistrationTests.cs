using ChatAgent.App.Extensions;
using ChatAgent.App.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace ChatAgent.App.Tests.Extensions;

/// <summary>
/// REFACTOR-CONFIG-001: the cart and coupon clients take their base addresses from
/// <c>IOptions&lt;ServiceUrlsOptions&gt;</c>, the instance the startup validation checked.
/// </summary>
public class ServiceUrlsRegistrationTests
{
    [Fact]
    public void AddServices_When_ServiceUrlsAreConfigured_Then_TheRefitClientsUseThem()
    {
        // Arrange
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:chatagentdb"] = "Host=localhost;Database=chatagentdb",
                ["AIAgent:ApiUrl"] = "https://openai.test",
                ["AIAgent:ApiKey"] = "unused",
                ["AIAgent:ModelId"] = "unused",
                ["ServiceUrls:CouponsApi"] = "https://coupons.test",
                ["ServiceUrls:ShoppingCartApi"] = "https://carts.test",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddServices(configuration);
        using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<IHttpClientFactory>();

        // Act
        var coupons = factory.CreateClient(Refit.UniqueName.ForType<ICouponsApi>());
        var carts = factory.CreateClient(Refit.UniqueName.ForType<ICartApi>());

        // Assert
        coupons.BaseAddress.ShouldBe(new Uri("https://coupons.test"));
        carts.BaseAddress.ShouldBe(new Uri("https://carts.test"));
    }
}
