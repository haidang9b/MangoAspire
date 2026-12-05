using Microsoft.EntityFrameworkCore;
using Products.API.Dtos;

namespace Products.API.Features.Settings;

public class GetSettings
{
    public class Query : IQuery<List<SettingDto>>
    {
        internal class Handler(ProductDbContext dbContext) : IRequestHandler<Query, ResultModel<List<SettingDto>>>
        {
            public async Task<ResultModel<List<SettingDto>>> HandleAsync(Query request, CancellationToken cancellationToken)
            {
                var settings = await dbContext.Settings
                    .AsNoTracking()
                    .OrderBy(x => x.Key)
                    .Select(x => new { x.Key, x.Value, x.ValueType })
                    .ToListAsync(cancellationToken);

                // The enum's name is formatted after materialising: it is a CLR concern, not a column.
                var data = settings
                    .Select(x => new SettingDto
                    {
                        Key = x.Key,
                        Value = x.Value,
                        ValueType = x.ValueType.ToString()
                    })
                    .ToList();

                return ResultModel<List<SettingDto>>.Create(data);
            }
        }
    }
}
