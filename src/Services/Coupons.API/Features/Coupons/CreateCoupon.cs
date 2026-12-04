using Mango.Core.Exceptions;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Coupons.API.Features.Coupons;

public class CreateCoupon
{
    /// <summary>
    /// The form a code is stored in: upper-case, like the seeded codes. The lookup is
    /// case-sensitive, so mixed case would make a code that shoppers fail to type back exactly.
    /// The create route uses it too, so its Location header names the stored code.
    /// </summary>
    public static string NormalizeCode(string code) => code.ToUpperInvariant();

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

                // Whole cents only: checkout subtracts the discount as-is, so 2.555 would put a
                // fraction of a cent on the order total that Orders and Payments receive.
                RuleFor(x => x.DiscountAmount)
                    .GreaterThan(0)
                    .PrecisionScale(18, 2, ignoreTrailingZeros: true)
                    .WithMessage("Discount amount may have at most 2 decimal places.");
            }
        }

        internal class Handler(CouponDbContext dbContext) : IRequestHandler<Command, ResultModel<Guid>>
        {
            public async Task<ResultModel<Guid>> HandleAsync(Command request, CancellationToken cancellationToken)
            {
                var code = NormalizeCode(request.Code);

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

                try
                {
                    await dbContext.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
                {
                    // Another admin created the same code between the check above and this insert;
                    // the unique index caught it. Answer as the check would have, not with a 500.
                    throw new DataVerificationException($"Coupon '{code}' already exists.", ex);
                }

                return ResultModel<Guid>.Create(coupon.Id);
            }
        }
    }
}
