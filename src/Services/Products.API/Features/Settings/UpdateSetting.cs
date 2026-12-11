using Mango.Core.Exceptions;
using Microsoft.EntityFrameworkCore;
using Products.API.Dtos;
using System.Globalization;

namespace Products.API.Features.Settings;

public class UpdateSetting
{
    public class Command : ICommand<SettingDto>
    {
        public required string Key { get; set; }

        public string? Value { get; set; }

        public class Validator : AbstractValidator<Command>
        {
            public Validator()
            {
                RuleFor(x => x.Key).NotEmpty().MaximumLength(100);
                RuleFor(x => x.Value).NotNull().MaximumLength(500);
            }
        }

        internal class Handler(ProductDbContext dbContext) : IRequestHandler<Command, ResultModel<SettingDto>>
        {
            // No thousands separators: "2,5" means 2.5 to a Vietnamese reader, and reading it as 25
            // would store a value ten times off. Rejecting it is the only safe answer.
            private const NumberStyles DecimalStyle = NumberStyles.Number & ~NumberStyles.AllowThousands;

            public async Task<ResultModel<SettingDto>> HandleAsync(Command request, CancellationToken cancellationToken)
            {
                var setting = await dbContext.Settings
                    .SingleOrDefaultAsync(x => x.Key == request.Key, cancellationToken)
                    ?? throw new DataVerificationException($"Setting '{request.Key}' was not found.");

                // The validator guarantees a non-null value.
                setting.Value = Normalize(setting, request.Value!);

                try
                {
                    await dbContext.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateConcurrencyException ex)
                {
                    // Another admin saved this setting after it was read here. Refuse rather than
                    // overwrite their change; the sync interceptor discards its event on the conflict.
                    throw new DataVerificationException(
                        $"Setting '{request.Key}' changed since you opened it. Reload it and try again.", ex);
                }

                return ResultModel<SettingDto>.Create(new SettingDto
                {
                    Key = setting.Key,
                    Value = setting.Value,
                    ValueType = setting.ValueType.ToString()
                });
            }

            private static string Normalize(Setting setting, string value)
            {
                var normalized = setting.ValueType switch
                {
                    SettingValueType.Text => value,
                    SettingValueType.Char => value.Length == 1 ? value : null,
                    SettingValueType.Integer => NormalizeInteger(setting.Key, value),
                    SettingValueType.Decimal => decimal.TryParse(value, DecimalStyle, CultureInfo.InvariantCulture, out var d)
                        ? d.ToString(CultureInfo.InvariantCulture)
                        : null,
                    SettingValueType.Boolean => bool.TryParse(value, out var b) ? (b ? "true" : "false") : null,
                    _ => null
                };

                return normalized
                    ?? throw new DataVerificationException(
                        $"Value for setting '{setting.Key}' is not a valid {setting.ValueType}.");
            }

            private static string? NormalizeInteger(string key, string value)
            {
                if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n))
                {
                    return null;
                }

                if (key == SettingKeys.ReorderThreshold && n < 0)
                {
                    throw new DataVerificationException($"Value for setting '{key}' must be 0 or more.");
                }

                return n.ToString(CultureInfo.InvariantCulture);
            }
        }
    }
}
