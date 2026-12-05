using Mango.Core.Exceptions;
using Microsoft.EntityFrameworkCore;
using System.Text.RegularExpressions;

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

        /// <summary>
        /// Optional: the <c>Version</c> the product was read at (from <c>ProductDto</c>). When
        /// given, the update is refused if the product changed since, so a stale form cannot
        /// overwrite stock reserved in the meantime. Callers that omit it keep the old behaviour.
        /// </summary>
        public uint? Version { get; set; }

        public class Validator : AbstractValidator<Command>
        {
            public Validator()
            {
                RuleFor(x => x.Id).NotEmpty();
                RuleFor(x => x.Name).NotEmpty();
                RuleFor(x => x.Price).GreaterThan(0);
                // Descriptions are plain text (SEC-XSS-001): reject "<" followed by a letter, "/", "!" or "?",
                // which is how HTML opens a tag, comment or bogus comment. Browsers never read "<" followed by
                // whitespace or a digit as markup, so "a < b" and "<3" still pass.
                RuleFor(x => x.Description)
                    .NotEmpty()
                    .Must(d => d is null || !Regex.IsMatch(d, @"<[a-zA-Z/!?]"))
                    .WithMessage("Description must be plain text; HTML markup is not allowed.");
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

                if (request.Version is { } version)
                {
                    // Check against the version the admin's form was loaded with, not the one just
                    // read: the UPDATE then carries WHERE xmin = <form version>.
                    dbContext.Entry(product).Property(p => p.Version).OriginalValue = version;
                }

                try
                {
                    await dbContext.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateConcurrencyException ex)
                {
                    // A checkout reserved or released stock after the product was read (by the
                    // form, or by this request). Saving would silently overwrite that change, so
                    // refuse and let the admin reload.
                    throw new DataVerificationException(
                        "This product changed since you opened it. Reload it and try again.", ex);
                }

                return ResultModel<bool>.Create(true);
            }
        }
    }
}
