namespace Products.API.Dtos;

public record StockLevelDto
{
    public Guid Id { get; init; }

    public required string Name { get; init; }

    public int Stock { get; init; }

    /// <summary>True when <see cref="Stock"/> is strictly below the reorder threshold.</summary>
    public bool IsLowStock { get; init; }
}
