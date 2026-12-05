using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Mango.Orchestrators.Tests;

/// <summary>Makes the next <c>SaveChangesAsync</c> throw, as Postgres would on a conflict.</summary>
internal sealed class FailNextSaveInterceptor : SaveChangesInterceptor
{
    public Exception? Exception { get; set; }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (Exception is { } exception)
        {
            Exception = null;
            throw exception;
        }

        return ValueTask.FromResult(result);
    }
}
