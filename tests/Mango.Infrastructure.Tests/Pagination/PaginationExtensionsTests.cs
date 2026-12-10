using Mango.Core.Pagination;

namespace Mango.Infrastructure.Tests.Pagination;

/// <summary>
/// BUGHUNT-001: anonymous catalog reads paginate with caller-supplied values, so a huge page index
/// must not wrap the offset negative (Postgres rejects it with a 500) and a huge page size must not
/// return the whole table.
/// </summary>
public class PaginationExtensionsTests
{
    private static IQueryable<int> Items(int count) => Enumerable.Range(1, count).AsQueryable();

    [Fact]
    public void Paginate_When_PageIndexOverflowsSkip_Then_ReturnsEmptyPage()
    {
        // Arrange - (int.MaxValue - 1) * 10 wraps an int to -20.
        var query = Items(30);

        // Act
        var page = query.Paginate(int.MaxValue, 10).ToList();

        // Assert
        page.ShouldBeEmpty();
    }

    [Fact]
    public void Paginate_When_PageSizeAboveMaximum_Then_ClampsTo100()
    {
        // Arrange
        var query = Items(500);

        // Act
        var page = query.Paginate(1, 1_000_000).ToList();

        // Assert
        page.Count.ShouldBe(PaginationExtensions.MaxPageSize);
        page.Count.ShouldBe(100);
    }

    [Fact]
    public void Paginate_When_PageSizeBelowTen_Then_UsesRequestedSize()
    {
        // Arrange
        var query = Items(30);

        // Act
        var page = query.Paginate(1, 5).ToList();

        // Assert
        page.ShouldBe([1, 2, 3, 4, 5]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-5)]
    public void Paginate_When_PageSizeMissingOrBelowOne_Then_UsesDefaultOfTen(int? pageSize)
    {
        // Arrange
        var query = Items(30);

        // Act
        var page = query.Paginate(1, pageSize).ToList();

        // Assert
        page.Count.ShouldBe(PaginationExtensions.DefaultPageSize);
    }

    [Fact]
    public void Paginate_When_SecondPage_Then_SkipsTheFirstPage()
    {
        // Arrange
        var query = Items(30);

        // Act
        var page = query.Paginate(2, 10).ToList();

        // Assert
        page.ShouldBe(Enumerable.Range(11, 10));
    }

    [Theory]
    [InlineData(5, 5)]
    [InlineData(1_000_000, 100)]
    [InlineData(0, 10)]
    public void PaginatedItems_When_Created_Then_ReportsThePageSizePaginateUsed(int requested, int expected)
    {
        // Arrange - the endpoints echo the requested size back in the page metadata.

        // Act
        var items = new PaginatedItems<string>(1, requested, 500, []);

        // Assert
        items.PageSize.ShouldBe(expected);
    }
}
