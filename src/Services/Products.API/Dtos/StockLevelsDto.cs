namespace Products.API.Dtos;

public record StockLevelsDto
{
    public int ReorderThreshold { get; init; }

    /// <summary>Every product, lowest stock first, then by name.</summary>
    public required List<StockLevelDto> Products { get; init; }
}
