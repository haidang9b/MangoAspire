namespace Mango.Core.Auth;

/// <summary>
/// The audience (<c>aud</c>) of each business API. Each API accepts only access tokens that name its
/// own audience, and both identity providers issue these exact names: Duende as API resources,
/// OpenIddict as resources of the <c>mango</c> scope.
/// </summary>
public static class ApiAudiences
{
    public const string Products = "products-api";

    public const string Coupons = "coupons-api";

    public const string ShoppingCart = "shoppingcart-api";

    public const string Orders = "orders-api";

    public const string ChatAgent = "chatagent-api";

    public const string Orchestrators = "orchestrators-api";

    /// <summary>
    /// Every API audience. A token granted the <c>mango</c> scope names all of them, because the SPA
    /// and Mango.Web call every API and services forward the user's token to each other.
    /// </summary>
    public static IReadOnlyList<string> All { get; } =
        [Products, Coupons, ShoppingCart, Orders, ChatAgent, Orchestrators];
}
