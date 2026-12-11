using Mango.Infrastructure.Sync;

namespace Products.API.Features.Catalog;

/// <summary>
/// Re-publishes every product and catalog type as a sync event, for a consumer that is empty or has
/// lost events. Returns the number of events published.
/// </summary>
public class PublishCatalogSnapshot
{
    public class Command : ICommand<int>
    {
        public class Validator : AbstractValidator<Command>
        {
            // The command carries no input; the validator exists because every command has one.
        }

        internal class Handler(ISyncSnapshotPublisher<ProductDbContext> publisher)
            : IRequestHandler<Command, ResultModel<int>>
        {
            public async Task<ResultModel<int>> HandleAsync(Command request, CancellationToken cancellationToken)
            {
                var count = await publisher.PublishAsync(null, cancellationToken);
                return ResultModel<int>.Create(count);
            }
        }
    }
}
