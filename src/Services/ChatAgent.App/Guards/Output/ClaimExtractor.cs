using ChatAgent.App.Guards.Grounding;
using ChatAgent.App.Guards.Input;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ChatAgent.App.Guards.Output;

/// <summary>
/// Pulls checkable claims out of a drafted answer, and flattens the captured tool results into
/// something they can be checked against.
/// </summary>
/// <remarks>
/// Every extractor is conservative in the same direction: it would rather miss a claim than
/// invent one. A missed claim costs a verification the LLM reviewer still performs; a fabricated
/// one blocks a correct answer, and a guard that blocks correct answers gets switched off.
/// </remarks>
internal static partial class ClaimExtractor
{
    /// <summary>
    /// Money written next to a currency marker. Bare numbers are deliberately not money - "serves
    /// 4" and "12 minutes" are not prices, and treating them as such fires on every draft.
    /// </summary>
    public static IReadOnlyList<(string Text, decimal Value)> ExtractMoney(string text)
    {
        var results = new List<(string, decimal)>();

        foreach (Match match in MoneyRegex().Matches(text))
        {
            var raw = match.Groups["amount"].Value;
            if (TryParseMoney(raw, out var value))
            {
                results.Add((match.Value.Trim(), value));
            }
        }

        return results;
    }

    public static IReadOnlyList<string> ExtractPercentages(string text)
        => [.. PercentageRegex().Matches(text).Select(m => m.Value.Trim())];

    public static IReadOnlyList<string> ExtractTimes(string text)
        => [.. TimeRegex().Matches(text).Select(m => m.Value.Trim())];

    public static IReadOnlyList<string> ExtractPhoneNumbers(string text)
        => [.. PhoneRegex().Matches(text).Select(m => m.Value.Trim())];

    public static IReadOnlyList<string> ExtractGuids(string text)
        => [.. GuidRegex().Matches(text).Select(m => m.Value)];

    public static IReadOnlyList<string> ExtractStockClaims(string text)
        => [.. StockClaimRegex().Matches(text).Select(m => m.Value.Trim())];

    /// <summary>True when the draft asserts anything checkable at all.</summary>
    /// <remarks>
    /// Drives the "no tools ran" rule. A greeting, a clarifying question or a refusal makes no
    /// claims and needs no grounding, so it must not be penalised for having none.
    /// </remarks>
    public static bool HasAnyClaim(string text)
        => ExtractMoney(text).Count > 0
            || ExtractPercentages(text).Count > 0
            || ExtractTimes(text).Count > 0
            || ExtractPhoneNumbers(text).Count > 0
            || ExtractGuids(text).Count > 0
            || ExtractStockClaims(text).Count > 0;

    /// <summary>
    /// Concatenates every captured tool result into one normalised haystack for containment tests.
    /// </summary>
    /// <remarks>
    /// Ids and links are removed: every product result carries a GUID, and its digits are not
    /// facts, so "$11" must not be grounded by the "11" in an id or an image path (BUGHUNT-001).
    /// Each is replaced with a space so the text on either side stays two tokens.
    /// </remarks>
    public static string Flatten(GroundingSnapshot grounding)
    {
        if (grounding.Entries.Count == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        foreach (var entry in grounding.Entries)
        {
            builder.Append(entry.Result).Append('\n');
        }

        var normalised = PromptFormatValidator.Normalise(builder.ToString());
        return GuidRegex().Replace(UrlRegex().Replace(normalised, " "), " ");
    }

    /// <summary>
    /// Whether a money value appears in the grounding, comparing numerically rather than
    /// textually so <c>$12.50</c>, <c>12,50</c> and <c>12.5</c> are the same amount.
    /// </summary>
    public static bool GroundingContainsMoney(string flattenedGrounding, decimal value)
    {
        foreach (var (_, groundedValue) in ExtractAllNumbers(flattenedGrounding))
        {
            if (groundedValue == value)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether the grounding carries an actual stock value for something.
    /// </summary>
    /// <remarks>
    /// Availability cannot be checked by text containment the way a price can: the assistant
    /// writes "in stock" while the tool returned <c>"availableStock":100</c>, so a containment
    /// test would reject every correct answer. What makes the claim grounded is that a tool
    /// returned a stock number at all - a null or absent value means nothing supports it.
    /// </remarks>
    public static bool GroundingHasStockValue(string flattenedGrounding)
        => StockValueRegex().IsMatch(flattenedGrounding);

    /// <summary>
    /// Whether a claim's significant text appears in the grounding as whole tokens. Normalised on
    /// both sides so casing and spacing differences do not count as a contradiction.
    /// </summary>
    /// <remarks>
    /// Punctuation varies freely between a tool's JSON and the assistant's prose ("9:00 am" vs
    /// "9:00am"), so any spacing or punctuation may sit between the claim's characters. What may
    /// not happen is a match that starts or ends inside a longer number or word ("25%" is not in
    /// "12.5"), or a decimal mark between two digits the claim writes side by side ("15%" is not
    /// "1.5"). The pattern is literal characters with separator runs between them, so it cannot
    /// backtrack badly.
    /// <para>
    /// A claim that starts with a digit may match leading zeros ("9:00" is in "09:00") but not the
    /// digits after a decimal mark ("50%" is not the cents of 12.50). One that ends with a digit may
    /// be followed by a unit ("10:00" is in "10:00h") but not by more digits or a decimal part
    /// ("50%" is not in "50.5").
    /// </para>
    /// </remarks>
    public static bool GroundingContains(string flattenedGrounding, string claim)
    {
        var pattern = new StringBuilder();
        var previous = '\0';
        var separated = false;
        // Only a time may skip leading zeros ("9:00" grounded by "09:00"): for anything else "5%"
        // would be grounded by the minutes of "09:05" or by a route number "03". And anything else
        // may not be the hour or the minutes of a time: "30%" is not grounded by "22:30".
        var isTime = claim.Contains(':');

        foreach (var c in PromptFormatValidator.Normalise(claim))
        {
            if (!char.IsLetterOrDigit(c))
            {
                separated = true;
                continue;
            }

            if (previous == '\0')
            {
                pattern.Append(char.IsDigit(c)
                    ? @"(?<![\p{L}\p{N}])(?<!\p{N}[.,])" + (isTime ? "0*" : @"(?<!\p{N}:)")
                    : @"(?<![\p{L}\p{N}])");
            }
            else
            {
                pattern.Append(!separated && char.IsDigit(previous) && char.IsDigit(c)
                    ? @"[^\p{L}\p{N}.,]*"
                    : @"[^\p{L}\p{N}]*");
            }

            pattern.Append(Regex.Escape(c.ToString()));
            previous = c;
            separated = false;
        }

        // Nothing alphanumeric to look for.
        if (previous == '\0')
        {
            return true;
        }

        pattern.Append(char.IsDigit(previous)
            ? @"(?![.,]?\p{N})" + (isTime ? "" : @"(?!:\p{N})")
            : @"(?![\p{L}\p{N}])");
        return Regex.IsMatch(flattenedGrounding, pattern.ToString());
    }

    /// <summary>
    /// Every number in the grounding, currency-marked or not. The grounding side is deliberately
    /// broader than the draft side: a price arrives as a bare <c>"price":12.5</c> in serialised
    /// tool output, and the draft's "$12.50" has to be able to match it. Only whole tokens count,
    /// though: digits glued to letters or other digits belong to an identifier, not a price.
    /// </summary>
    private static IReadOnlyList<(string Text, decimal Value)> ExtractAllNumbers(string text)
    {
        var results = new List<(string, decimal)>();

        foreach (Match match in BareNumberRegex().Matches(text))
        {
            if (TryParseMoney(match.Value, out var value))
            {
                results.Add((match.Value, value));
            }
        }

        return results;
    }

    private static bool TryParseMoney(string raw, out decimal value)
    {
        var cleaned = raw.Replace(" ", string.Empty);

        // A comma is a decimal separator in some locales and a thousands separator in others.
        // Treat "12,50" as 12.50 and "1,250" as 1250 by looking at the digits that follow it.
        if (cleaned.Contains(',') && !cleaned.Contains('.'))
        {
            var index = cleaned.LastIndexOf(',');
            var fractionDigits = cleaned.Length - index - 1;
            cleaned = fractionDigits is 1 or 2
                ? cleaned.Remove(index, 1).Insert(index, ".")
                : cleaned.Replace(",", string.Empty);
        }
        else
        {
            cleaned = cleaned.Replace(",", string.Empty);
        }

        return decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
    }

    [GeneratedRegex(
        @"(?:[$£€]\s?(?<amount>\d{1,3}(?:[.,]\d{3})*(?:[.,]\d{1,2})?|\d+(?:[.,]\d{1,2})?))|(?:(?<amount>\d{1,3}(?:[.,]\d{3})*(?:[.,]\d{1,2})?|\d+(?:[.,]\d{1,2})?)\s?(?:dollars?|usd|euros?|eur|pounds?|gbp))",
        RegexOptions.IgnoreCase)]
    private static partial Regex MoneyRegex();

    [GeneratedRegex(@"\d{1,3}(?:[.,]\d+)?\s?%")]
    private static partial Regex PercentageRegex();

    [GeneratedRegex(@"\b\d{1,2}(?::\d{2})?\s?(?:am|pm)\b|\b\d{1,2}:\d{2}\b", RegexOptions.IgnoreCase)]
    private static partial Regex TimeRegex();

    [GeneratedRegex(@"\+?\d[\d\s().-]{7,}\d")]
    private static partial Regex PhoneRegex();

    [GeneratedRegex(@"\b[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\b", RegexOptions.IgnoreCase)]
    private static partial Regex GuidRegex();

    [GeneratedRegex(
        @"\b(?:in stock|out of stock|sold out|sold-out|we have \d+|only \d+ left|\d+ (?:left|remaining|available)|currently (?:un)?available)\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex StockClaimRegex();

    [GeneratedRegex(@"(?<![\p{L}\p{N}])(?:\d{1,3}(?:[.,]\d{3})*(?:[.,]\d{1,2})?|\d+(?:[.,]\d{1,2})?)(?![\p{L}\p{N}])")]
    private static partial Regex BareNumberRegex();

    // Stops at the quote that closes a JSON string, so the fields after a URL survive.
    [GeneratedRegex(@"https?://[^\s""'<>()\[\]{}]+", RegexOptions.IgnoreCase)]
    private static partial Regex UrlRegex();

    // Matches the serialised DTO field with a number after it, and deliberately not with null.
    [GeneratedRegex(@"availablestock""?\s*[:=]\s*\d+", RegexOptions.IgnoreCase)]
    private static partial Regex StockValueRegex();
}
