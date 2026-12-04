using Microsoft.EntityFrameworkCore;
using Products.API.Dtos;
using System.Globalization;

namespace Products.API.Features.Products;

/// <summary>
/// Every product's stock, flagged against the store-wide reorder threshold. Feeds the admin
/// low-stock chart, which needs the whole catalogue in one call rather than paged.
/// </summary>
public class GetStockLevels
{
    public class Query : IQuery<StockLevelsDto>
    {
        internal class Handler(ProductDbContext dbContext) : IRequestHandler<Query, ResultModel<StockLevelsDto>>
        {
            public async Task<ResultModel<StockLevelsDto>> HandleAsync(Query request, CancellationToken cancellationToken)
            {
                var thresholdValue = await dbContext.Settings
                    .AsNoTracking()
                    .Where(x => x.Key == SettingKeys.ReorderThreshold)
                    .Select(x => x.Value)
                    .SingleOrDefaultAsync(cancellationToken);

                // A missing or unparsable row should not take the chart down: fall back to the seed.
                var threshold = int.TryParse(thresholdValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                    ? parsed
                    : SettingKeys.DefaultReorderThreshold;

                var products = await dbContext.Products
                    .AsNoTracking()
                    .OrderBy(x => x.AvailableStock)
                    .ThenBy(x => x.Name)
                    .Select(x => new StockLevelDto
                    {
                        Id = x.Id,
                        Name = x.Name,
                        Stock = x.AvailableStock,
                        IsLowStock = x.AvailableStock < threshold
                    })
                    .ToListAsync(cancellationToken);

                return ResultModel<StockLevelsDto>.Create(new StockLevelsDto
                {
                    ReorderThreshold = threshold,
                    Products = products
                });
            }
        }
    }
}
