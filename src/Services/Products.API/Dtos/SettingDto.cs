namespace Products.API.Dtos;

public record SettingDto
{
    public required string Key { get; init; }

    public required string Value { get; init; }

    /// <summary>The <see cref="SettingValueType"/> name, e.g. <c>Integer</c>.</summary>
    public required string ValueType { get; init; }
}
