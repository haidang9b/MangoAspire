using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;

namespace Mango.Infrastructure.ProcessedMessages;

public class ProcessedMessageRepository<TDbContext>(TDbContext dbContext) : IProcessedMessageRepository
    where TDbContext : DbContext
{
    public async Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken = default)
    {
        // Id only, like the primary key that TryCreateAsync's ON CONFLICT targets.
        return await dbContext.Set<ProcessedMessage>()
            .AnyAsync(m => m.Id == id, cancellationToken);
    }

    public async Task<bool> TryCreateAsync(Guid id, string typeName, CancellationToken cancellationToken = default)
    {
        // Outside a transaction the row would commit on its own, marking the message processed
        // even if the command then failed.
        if (dbContext.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException(
                "Processed messages must be recorded inside the command's transaction: register IdentifiedBehavior after TxBehavior.");
        }

        // ON CONFLICT DO NOTHING rather than catching a unique violation: a concurrent copy's insert
        // waits for the first copy's transaction and then inserts nothing — no aborted transaction,
        // no exception, no error log. Raw SQL also keeps the row out of the change tracker, so the
        // handler's own SaveChangesAsync never re-sends it.
        var inserted = await dbContext.Database.ExecuteSqlRawAsync(
            BuildInsertSql(),
            [id, typeName, DateTime.UtcNow],
            cancellationToken);

        return inserted > 0;
    }

    internal string BuildInsertSql()
    {
        var entityType = dbContext.Model.FindEntityType(typeof(ProcessedMessage))
            ?? throw new InvalidOperationException($"{typeof(TDbContext).Name} does not map {nameof(ProcessedMessage)}.");
        var tableName = entityType.GetTableName()!;
        var table = StoreObjectIdentifier.Table(tableName, entityType.GetSchema());
        var sql = dbContext.GetService<ISqlGenerationHelper>();

        string Column(string property) => sql.DelimitIdentifier(entityType.FindProperty(property)!.GetColumnName(table)!);

        return string.Concat(
            "INSERT INTO ", sql.DelimitIdentifier(tableName, entityType.GetSchema()),
            " (", Column(nameof(ProcessedMessage.Id)), ", ", Column(nameof(ProcessedMessage.Name)), ", ",
            Column(nameof(ProcessedMessage.ProcessedDate)), ") VALUES ({0}, {1}, {2}) ON CONFLICT (",
            Column(nameof(ProcessedMessage.Id)), ") DO NOTHING");
    }
}
