namespace Products.API.Dtos;

public record ProductDto
{
    public Guid Id { get; set; }

    public required string Name { get; set; }

    public decimal Price { get; set; }

    public required string Description { get; set; }

    public string? CategoryName { get; set; }

    public int? CatalogTypeId { get; set; }

    public required string ImageUrl { get; set; }

    public int Stock { get; set; }

    /// <summary>
    /// Row version (PostgreSQL <c>xmin</c>) the product was read at. Send it back on
    /// <c>PUT /api/products</c> so an edit made from a stale form is refused instead of
    /// overwriting stock reserved since.
    /// </summary>
    public uint Version { get; set; }
}

