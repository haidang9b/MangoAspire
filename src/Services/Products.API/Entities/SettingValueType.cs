namespace Products.API.Entities;

/// <summary>
/// The type a <see cref="Setting"/>'s text value must parse as. Stored by name.
/// </summary>
public enum SettingValueType
{
    Text,
    Char,
    Integer,
    Decimal,
    Boolean
}
