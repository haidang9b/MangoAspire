using Mango.Core.Exceptions;
using Microsoft.EntityFrameworkCore;
using Products.API.Dtos;

namespace Products.API.Features.Products;

public class GetProductById
{
    public class Query : IQuery<ProductDto>
    {
        public Guid ProductId { get; set; }

        internal class Handler(ProductDbContext dbContext) : IRequestHandler<Query, ResultModel<ProductDto>>
        {
            public async Task<ResultModel<ProductDto>> HandleAsync(Query request, CancellationToken cancellationToken)
            {
                var product = await dbContext.Products
                    .AsNoTracking()
                    .Where(x => x.Id == request.ProductId)
                    .Select(x => new ProductDto
                    {
                        Id = x.Id,
                        Name = x.Name,
                        Price = x.Price,
                        CatalogTypeId = x.CatalogTypeId,
                        CategoryName = x.CatalogType!.Type,
                        Description = x.Description,
                        ImageUrl = x.ImageUrl,
                        Stock = x.AvailableStock,
                        Version = x.Version
                    }).FirstOrDefaultAsync(cancellationToken)

                    ?? throw new DataVerificationException("Product not found");

                return ResultModel<ProductDto>.Create(product);
            }
        }
    }
}
