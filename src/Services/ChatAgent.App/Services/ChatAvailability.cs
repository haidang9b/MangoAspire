using ChatAgent.App.Data;
using ChatAgent.App.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace ChatAgent.App.Services;

/// <summary>
/// Reads the replicated <c>chat.enabled</c> setting. Only an explicit <c>false</c> turns chat off:
/// a missing, tombstoned or unparsable row leaves it on. Not cached, so a synced change applies at once.
/// </summary>
public class ChatAvailability(ChatAgentDbContext dbContext) : IChatAvailability
{
    private const string ChatEnabledKey = "chat.enabled";

    public async Task<bool> IsEnabledAsync(CancellationToken cancellationToken)
    {
        // The query filter hides tombstones, so a deleted row reads as missing.
        var value = await dbContext.StoreSettings
            .AsNoTracking()
            .Where(x => x.Id == ChatEnabledKey)
            .Select(x => x.Value)
            .FirstOrDefaultAsync(cancellationToken);

        return !(bool.TryParse(value, out var enabled) && !enabled);
    }
}
