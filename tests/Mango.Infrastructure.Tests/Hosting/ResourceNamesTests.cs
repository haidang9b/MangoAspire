using Mango.Core.Hosting;

namespace Mango.Infrastructure.Tests.Hosting;

/// <summary>
/// REFACTOR-CONFIG-001: the shared resource names keep the values the AppHost used before they were
/// shared. A renamed database is created empty beside the existing one on the dev volume.
/// </summary>
public class ResourceNamesTests
{
    [Theory]
    [InlineData(ResourceNames.EventBus, "eventbus")]
    [InlineData(ResourceNames.Postgres, "postgres")]
    [InlineData(ResourceNames.Databases.Products, "productdb")]
    [InlineData(ResourceNames.Databases.Orders, "orderdb")]
    [InlineData(ResourceNames.Databases.Payments, "paymentdb")]
    [InlineData(ResourceNames.Databases.Coupons, "coupondb")]
    [InlineData(ResourceNames.Databases.Identity, "identitydb")]
    [InlineData(ResourceNames.Databases.OpenIdentity, "openidentitydb")]
    [InlineData(ResourceNames.Databases.ShoppingCart, "shoppingcartdb")]
    [InlineData(ResourceNames.Databases.SagaOrchestrators, "sagaorchestratorsdb")]
    [InlineData(ResourceNames.Databases.ChatAgent, "chatagentdb")]
    [InlineData(ResourceNames.Services.IdentityApp, "identity-app")]
    [InlineData(ResourceNames.Services.OpenIdentityApp, "openidentity-app")]
    [InlineData(ResourceNames.Services.ProductsApi, "products-api")]
    [InlineData(ResourceNames.Services.CouponsApi, "coupons-api")]
    [InlineData(ResourceNames.Services.ShoppingCartApi, "shoppingcart-api")]
    [InlineData(ResourceNames.Services.OrdersApi, "orders-api")]
    [InlineData(ResourceNames.Services.PaymentsApi, "payments-api")]
    [InlineData(ResourceNames.Services.ChatAgentApp, "chatagent-app")]
    [InlineData(ResourceNames.Services.MangoWeb, "mango-web")]
    [InlineData(ResourceNames.Services.SagaOrchestrators, "mango-saga-orchestrators")]
    [InlineData(ResourceNames.Services.Gateway, "mango-gateway")]
    public void ResourceName_When_Compared_Then_KeepsItsOriginalValue(string actual, string expected)
    {
        // Arrange - the values in AppHost.cs before REFACTOR-CONFIG-001.

        // Act & Assert
        actual.ShouldBe(expected);
    }
}
