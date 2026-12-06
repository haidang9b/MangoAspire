namespace ChatAgent.App.Plugins.Interfaces;

public interface ICartPlugin
{
    Task<bool> ApplyCouponAsync(string code, CancellationToken cancellationToken = default);
    Task<bool> AddProductAsync(Guid productId, int count, CancellationToken cancellationToken = default);
    Task<CartDto?> GetCurrentCartAsync(CancellationToken cancellationToken = default);
}
