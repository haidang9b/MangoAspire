using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ShoppingCart.API.Extensions;

namespace ShoppingCart.API.Tests.Extensions;

/// <summary>
/// Guards the service's real Refit registration. Refit 14 only ships generated clients: a
/// client registered with the plain <c>AddRefitClient</c>, or declared in a project that
/// gets Refit only transitively (so its source generator never runs), compiles cleanly and
/// then throws "needs the reflection request builder" when the container resolves it, which
/// failed every checkout with a 500.
/// </summary>
public class RefitClientRegistrationTests
{
    [Fact]
    public void AddServices_When_CouponsApiIsResolved_Then_ReturnsAGeneratedClient()
    {
        // Arrange
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:shoppingcartdb"] = "Host=localhost;Database=shoppingcartdb",
                ["ServiceUrls:CouponsApi"] = "https://coupons-api",
                ["ServiceUrls:IdentityApp"] = "https://identity-app",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddServices(configuration);
        using var provider = services.BuildServiceProvider();

        // Act
        var client = Should.NotThrow(() => provider.GetRequiredService<ICouponsApi>());

        // Assert
        // Generated implementations live under Refit.Implementation; a reflection proxy would not.
        client.GetType().FullName.ShouldNotBeNull().ShouldStartWith("Refit.Implementation");
    }
}
