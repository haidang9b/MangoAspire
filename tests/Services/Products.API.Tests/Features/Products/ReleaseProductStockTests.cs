namespace Products.API.Tests.Features.Products;

/// <summary>
/// The release itself is an <c>ExecuteUpdate</c>, which EF InMemory cannot run, so only the
/// per-product summing is tested here; the e2e suite covers the release against Postgres.
/// </summary>
public class ReleaseProductStockTests
{
    [Fact]
    public void SumByProduct_When_ProductListedTwice_Then_ReleasesTheSummedQuantityOnce()
    {
        // Arrange - a reservation sums repeated product ids, so the release must too; a duplicate
        // key used to throw, dead-letter the release and strand the reserved stock.
        var productId = Guid.NewGuid();
        var otherProductId = Guid.NewGuid();
        ReleaseProductStock.Command.StockItem[] items =
        [
            new(productId, 2),
            new(otherProductId, 1),
            new(productId, 3)
        ];

        // Act
        var quantities = ReleaseProductStock.Handler.SumByProduct(items);

        // Assert
        quantities.Count.ShouldBe(2);
        quantities[productId].ShouldBe(5);
        quantities[otherProductId].ShouldBe(1);
    }

    [Fact]
    public void Validate_When_ItemsEmpty_Then_IsValid()
    {
        // Arrange - an empty release has nothing to undo; failing validation would only
        // dead-letter it. Only a missing CorrelationId is a validation error.
        var validator = new ReleaseProductStock.Validator();
        var command = new ReleaseProductStock.Command { CorrelationId = Guid.NewGuid(), Items = [] };

        // Act
        var result = validator.Validate(command);

        // Assert
        result.IsValid.ShouldBeTrue();
    }
}
