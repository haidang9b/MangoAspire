using FluentValidation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ShoppingCart.API.Extensions;
using ShoppingCart.API.Features.Carts.Checkout;

namespace ShoppingCart.API.Tests.Extensions;

/// <summary>
/// REFACTOR-VSA-001: RemoveCoupon had no validator, so a token without a user id reached the handler.
/// </summary>
public class ValidatorRegistrationTests
{
    [Fact]
    public void AddServices_When_Registered_Then_ValidationBehaviorFindsTheRemoveCouponValidator()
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

        // Act
        services.AddServices(configuration);

        // Assert
        services.Where(d => d.ServiceType == typeof(IValidator<RemoveCoupon.Command>))
            .Select(d => d.ImplementationType)
            .ShouldBe([typeof(RemoveCoupon.Validator)]);
    }

    [Fact]
    public void AddServices_When_Registered_Then_CheckoutAndApplyCouponKeepTheirValidators()
    {
        // Arrange - PERF-API-001 made both plain requests (no TxBehavior); validation must still run.
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:shoppingcartdb"] = "Host=localhost;Database=shoppingcartdb",
                ["ServiceUrls:CouponsApi"] = "https://coupons-api",
                ["ServiceUrls:IdentityApp"] = "https://identity-app",
            })
            .Build();
        var services = new ServiceCollection();

        // Act
        services.AddServices(configuration);

        // Assert
        services.Where(d => d.ServiceType == typeof(IValidator<CheckoutDto>))
            .Select(d => d.ImplementationType)
            .ShouldBe([typeof(CheckoutRequestValidator)]);
        services.Where(d => d.ServiceType == typeof(IValidator<ApplyCoupon.Command>))
            .Select(d => d.ImplementationType)
            .ShouldBe([typeof(ApplyCoupon.Validator)]);
    }
}
