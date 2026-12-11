namespace Mango.Core.Pagination;

public static class PaginationExtensions
{
    /// <summary>The page size used when none, or one below 1, is requested.</summary>
    public const int DefaultPageSize = 10;

    /// <summary>The largest page any caller gets; a larger request is cut to this.</summary>
    public const int MaxPageSize = 100;

    /// <summary>
    /// The page size <see cref="Paginate{T}"/> uses for a requested size: <see cref="DefaultPageSize"/>
    /// when none or less than 1 is requested, and at most <see cref="MaxPageSize"/>.
    /// </summary>
    public static int EffectivePageSize(int? pageSize) =>
        pageSize is null or < 1 ? DefaultPageSize : Math.Min(pageSize.Value, MaxPageSize);

    /// <summary>
    /// Applies Skip and Take to an IQueryable based on page index and size.
    /// Page index is 1-based (first page = 1).
    /// </summary>
    public static IQueryable<T> Paginate<T>(this IQueryable<T> query, int? pageIndex, int? pageSize)
    {
        var pageIndexValue = Math.Max(1, pageIndex ?? 1);

        var pageSizeValue = EffectivePageSize(pageSize);

        // In long: a large page index would wrap an int offset negative, which Postgres rejects.
        var skip = (pageIndexValue - 1L) * pageSizeValue;

        // No page starts past int.MaxValue rows, and Skip takes an int.
        return skip > int.MaxValue
            ? query.Take(0)
            : query.Skip((int)skip).Take(pageSizeValue);
    }
}
