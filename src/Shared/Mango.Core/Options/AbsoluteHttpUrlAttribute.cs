using System.ComponentModel.DataAnnotations;

namespace Mango.Core.Options;

/// <summary>
/// Validates that an options property holds an absolute <c>http</c> or <c>https</c> URL. A missing or
/// blank value is invalid too, so the attribute alone marks the setting as required.
/// </summary>
/// <remarks>
/// Stricter than <see cref="UrlAttribute"/>, which only checks the scheme prefix and accepts
/// <c>ftp://</c>. Nothing is resolved or contacted: an unreachable host is valid.
/// </remarks>
[AttributeUsage(AttributeTargets.Property)]
public sealed class AbsoluteHttpUrlAttribute : ValidationAttribute
{
    public AbsoluteHttpUrlAttribute()
        : base("{0} must be an absolute http or https URL.")
    {
    }

    public override bool IsValid(object? value)
        => value is string text
            && Uri.TryCreate(text, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}
