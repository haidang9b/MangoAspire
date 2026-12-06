using ChatAgent.App.Dtos;

namespace ChatAgent.App.Plugins.Interfaces;

public interface IProductsPlugin
{
    Task<IEnumerable<ProductSummaryDto>> GetAllProductsAsync(CancellationToken cancellationToken = default);
    Task<IEnumerable<ProductSummaryDto>> SearchProductsAsync(string searchTerm, CancellationToken cancellationToken = default);
    Task<ProductSummaryDto?> GetProductByIdAsync(Guid productId, CancellationToken cancellationToken = default);
    Task<IEnumerable<string>> GetCategoriesAsync(CancellationToken cancellationToken = default);
    Task<string> SearchStoreInfoAsync(string question, CancellationToken cancellationToken = default);
}
