using Mango.Core.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace Coupons.API.Features.Coupons;

public class CreateCoupon
{
    public record Command : ICommand<Guid>
    {
        public required string Code { get; init; }

        public decimal DiscountAmount { get; init; }

        public class Validator : AbstractValidator<Command>
        {
            public Validator()
            {
                // The code travels in the lookup URL path (/api/coupons/{code}) and shoppers type
                // it, so it is kept to characters that need no escaping. 50 matches ShoppingCart's
                // ApplyCoupon limit. \z, not $: in .NET, $ also matches before a final newline, so
                // "10OFF\n" would pass and be stored as a second, untypeable 10OFF.
                RuleFor(x => x.Code)
                    .NotEmpty()
                    .MaximumLength(50)
                    .Matches(@"^[A-Za-z0-9_-]+\z")
                    .WithMessage("Coupon code may contain only letters, digits, '-' and '_'.");

                RuleFor(x => x.DiscountAmount).GreaterThan(0);
            }
        }

        internal class Handler(CouponDbContext dbContext) : IRequestHandler<Command, ResultModel<Guid>>
        {
            public async Task<ResultModel<Guid>> HandleAsync(Command request, CancellationToken cancellationToken)
            {
                // Stored upper-case, like the seeded codes. The lookup is case-sensitive, so mixed
                // case would make a code that shoppers fail to type back exactly.
                var code = request.Code.ToUpperInvariant();

                // Compared upper-cased so a code added by hand in another case still counts.
                var exists = await dbContext.Coupons
                    .AnyAsync(x => x.Code.ToUpper() == code, cancellationToken);

                if (exists)
                {
                    throw new DataVerificationException($"Coupon '{code}' already exists.");
                }

                var coupon = new Coupon
                {
                    Id = Guid.NewGuid(),
                    Code = code,
                    DiscountAmount = request.DiscountAmount,
                    IsActive = true
                };

                await dbContext.Coupons.AddAsync(coupon, cancellationToken);
                await dbContext.SaveChangesAsync(cancellationToken);

                return ResultModel<Guid>.Create(coupon.Id);
            }
        }
    }
}
