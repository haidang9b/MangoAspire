using Mango.Core.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace Products.API.Features.Products;

public class DeleteProduct
{
    public record Command : ICommand<bool>
    {
        public Guid Id { get; set; }

        public class Validator : AbstractValidator<Command>
        {
            public Validator()
            {
                RuleFor(x => x.Id).NotEmpty();
            }
        }

        internal class Handler(ProductDbContext dbContext) : IRequestHandler<Command, ResultModel<bool>>
        {
            public async Task<ResultModel<bool>> HandleAsync(Command request, CancellationToken cancellationToken)
            {
                var product = await dbContext.Products.FindAsync([request.Id], cancellationToken)
                    ?? throw new DataVerificationException("Product not found");

                dbContext.Remove(product);

                try
                {
                    await dbContext.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateConcurrencyException ex)
                {
                    // The DELETE carries WHERE xmin = <read version>; a checkout reserved or
                    // released stock in between. Answer as a business error, not a 500.
                    throw new DataVerificationException(
                        "This product changed while it was being deleted. Reload it and try again.", ex);
                }

                return ResultModel<bool>.Create(true);
            }
        }
    }
}
