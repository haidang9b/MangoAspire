namespace Mango.Core.Pagination;

public class PaginatedItems<TEntity>(int pageIndex, int pageSize, long count, IEnumerable<TEntity> data)
    where TEntity : class
{
    public int PageIndex { get; } = pageIndex;

    /// <summary>
    /// The size <see cref="PaginationExtensions.Paginate{T}"/> used, not the one requested, so the
    /// metadata matches the rows returned.
    /// </summary>
    public int PageSize { get; } = PaginationExtensions.EffectivePageSize(pageSize);

    public long Count { get; } = count;

    public IEnumerable<TEntity> Data { get; } = data;

    public int TotalPages => (int)Math.Ceiling(Count / (double)PageSize);

    public bool HasPreviousPage => PageIndex > 1;

    public bool HasNextPage => PageIndex < TotalPages;
}

