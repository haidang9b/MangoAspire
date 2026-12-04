using Mango.Core.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace Products.API.Features.Products;

public class UpdateProduct
{
    public class Command : ICommand<bool>
    {
        public Guid Id { get; set; }

        public required string Name { get; set; }

        public decimal Price { get; set; }

        public required string Description { get; set; }

        //public string CategoryName { get; set; }

        public int? CatalogTypeId { get; set; }

        public required string ImageUrl { get; set; }

        public int Stock { get; set; }

        public class Validator : AbstractValidator<Command>
        {
            public Validator()
            {
                RuleFor(x => x.Id).NotEmpty();
                RuleFor(x => x.Name).NotEmpty();
                RuleFor(x => x.Price).GreaterThan(0);
                RuleFor(x => x.Description).NotEmpty();
                //RuleFor(x => x.CategoryName).NotEmpty();
                RuleFor(x => x.ImageUrl).NotEmpty();
                RuleFor(x => x.Stock).GreaterThanOrEqualTo(0);
            }
        }

        internal class Handler(ProductDbContext dbContext) : IRequestHandler<Command, ResultModel<bool>>
        {
            public async Task<ResultModel<bool>> HandleAsync(Command request, CancellationToken cancellationToken)
            {
                var product = await dbContext.Products.FindAsync([request.Id], cancellationToken: cancellationToken)
                    ?? throw new DataVerificationException("Product not found");

                product.Name = request.Name;
                product.Price = request.Price;
                product.Description = request.Description;
                product.CatalogTypeId = request.CatalogTypeId;
                product.ImageUrl = request.ImageUrl;
                product.AvailableStock = request.Stock;

                try
                {
                    await dbContext.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateConcurrencyException ex)
                {
                    // A checkout reserved or released stock after we read the product. Saving
                    // would silently overwrite that change, so refuse and let the admin reload.
                    throw new DataVerificationException(
                        "The product was changed by another request. Reload it and try again.", ex);
                }

                return ResultModel<bool>.Create(true);
            }
        }
    }
}
