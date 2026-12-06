namespace Mango.Core.Hosting;

/// <summary>
/// Names of the Aspire resources, shared by the AppHost (which declares them) and the services
/// (which resolve their connection strings and service-discovery URLs by them).
/// </summary>
/// <remarks>
/// Never change a value: a database name is the name of an existing database on the shared dev
/// Postgres volume, and a renamed one would be created empty beside it.
/// </remarks>
public static class ResourceNames
{
    /// <summary>The RabbitMQ broker; also the connection-string name every consumer passes.</summary>
    public const string EventBus = "eventbus";

    public const string Postgres = "postgres";

    /// <summary>The databases on <see cref="Postgres"/>, one per service.</summary>
    public static class Databases
    {
        public const string Products = "productdb";
        public const string Orders = "orderdb";
        public const string Payments = "paymentdb";
        public const string Coupons = "coupondb";
        public const string Identity = "identitydb";
        public const string OpenIdentity = "openidentitydb";
        public const string ShoppingCart = "shoppingcartdb";
        public const string SagaOrchestrators = "sagaorchestratorsdb";
        public const string ChatAgent = "chatagentdb";
    }

    /// <summary>The project resources; service discovery resolves <c>https://&lt;name&gt;</c>.</summary>
    public static class Services
    {
        public const string IdentityApp = "identity-app";
        public const string OpenIdentityApp = "openidentity-app";
        public const string ProductsApi = "products-api";
        public const string CouponsApi = "coupons-api";
        public const string ShoppingCartApi = "shoppingcart-api";
        public const string OrdersApi = "orders-api";
        public const string PaymentsApi = "payments-api";
        public const string ChatAgentApp = "chatagent-app";
        public const string MangoWeb = "mango-web";
        public const string SagaOrchestrators = "mango-saga-orchestrators";
        public const string Gateway = "mango-gateway";
    }
}
