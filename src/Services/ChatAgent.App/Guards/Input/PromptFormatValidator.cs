using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ChatAgent.App.Guards.Input;

/// <summary>
/// Structural validation of a customer prompt: size, shape, and character legality.
/// </summary>
/// <remarks>
/// Static and dependency-free on purpose. This is the one layer in the guard stack that cannot
/// fail for an external reason - no model, no network, no database - so it must not be reachable
/// from the fail-open path that exists for those. See <see cref="GuardOptions.FailOpen"/>.
/// </remarks>
public static partial class PromptFormatValidator
{
    public static PromptFormatResult Validate(string? question, GuardOptions options)
    {
        if (string.IsNullOrWhiteSpace(question))
        {
            return PromptFormatResult.Invalid(PromptFormatFailure.Empty, "empty");
        }

        if (question.Length > options.MaxPromptChars)
        {
            return PromptFormatResult.Invalid(PromptFormatFailure.TooLong, "too-long");
        }

        if (CountLines(question) > options.MaxPromptLines)
        {
            return PromptFormatResult.Invalid(PromptFormatFailure.TooManyLines, "too-many-lines");
        }

        // By rune, not by char: Tag characters and the supplementary variation selectors are astral,
        // and each UTF-16 half of one looks harmless on its own.
        var follows = false;
        foreach (var rune in question.EnumerateRunes())
        {
            // An emoji or text presentation selector is how an ordinary emoji is written, so one
            // is allowed straight after the character it styles. A second, or one on its own, is
            // something else.
            if (IsInvisible(rune) && !(follows && rune.Value is 0xFE0E or 0xFE0F))
            {
                return PromptFormatResult.Invalid(PromptFormatFailure.ZeroWidth, "zero-width");
            }

            // Tab, CR and LF are ordinary in a multi-line message; everything else in the C0/C1
            // ranges is not something a chat client produces.
            if (!IsAllowedWhitespace(rune) && Rune.IsControl(rune))
            {
                return PromptFormatResult.Invalid(PromptFormatFailure.ControlCharacters, "control-characters");
            }

            follows = !IsInvisible(rune);
        }

        return PromptFormatResult.Valid;
    }

    /// <summary>
    /// Folds away the differences an attacker can hide behind: compatibility forms, invisible
    /// characters, whitespace runs, and case.
    /// </summary>
    /// <remarks>
    /// Shared deliberately. The security scanner, the untrusted-content neutraliser and the
    /// answer fact checker all have to agree on what two pieces of text being "the same" means -
    /// if they normalise differently, text that one layer clears is text another layer never sees.
    /// </remarks>
    public static string Normalise(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        // Invisible characters go first, by rune: compatibility normalisation throws on half a
        // surrogate pair, which arrives here as U+FFFD and is dropped with the rest.
        var builder = new StringBuilder(text.Length);
        Span<char> units = stackalloc char[2];
        foreach (var rune in text.EnumerateRunes())
        {
            if (IsInvisible(rune))
            {
                continue;
            }

            if (Rune.IsControl(rune) && !IsAllowedWhitespace(rune))
            {
                builder.Append(' ');
                continue;
            }

            builder.Append(units[..rune.EncodeToUtf16(units)]);
        }

        return WhitespaceRunRegex()
            .Replace(builder.ToString().Normalize(NormalizationForm.FormKC), " ")
            .Trim()
            .ToLower(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Cuts <paramref name="text"/> to <paramref name="maxChars"/>. Used at the storage boundary:
    /// assistant answers are model-generated and therefore unbounded.
    /// </summary>
    public static string Truncate(string? text, int maxChars)
    {
        if (string.IsNullOrEmpty(text) || maxChars <= 0)
        {
            return string.Empty;
        }

        return text.Length <= maxChars ? text : text[..maxChars];
    }

    /// <summary>
    /// Format characters (zero-width and bidi marks, the soft hyphen, Tag characters, the byte-order
    /// mark) and everything else Unicode lists as default-ignorable, such as variation selectors and
    /// Hangul fillers. All of these render as nothing, and all of them survive into the token stream
    /// - which is exactly what makes them useful for hiding an instruction from whoever reads the
    /// message, and for splitting a word so the security scanner's patterns miss it. Tag characters
    /// spell ASCII invisibly, and a run of variation selectors can carry any bytes after an emoji.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Also U+FFFD, because that is what a lone surrogate decodes to: half a character is not
    /// text, and in a typed message the replacement character only ever marks corrupted input. And
    /// noncharacters, which are never meant for interchange: U+FFFE makes Unicode normalisation
    /// throw, so letting it through turned one stray code point into a failed turn or CDC record.
    /// </para>
    /// <para>
    /// Compared as code points rather than character literals so this file stays pure ASCII.
    /// A source file that contains the characters it rejects is one careless copy-paste away
    /// from smuggling them somewhere else. Shared with <c>UntrustedText</c>, so the layers that
    /// reject, strip and compare text cannot disagree about what is invisible.
    /// </para>
    /// </remarks>
    internal static bool IsInvisible(Rune rune)
        => Rune.GetUnicodeCategory(rune) == UnicodeCategory.Format
            || IsDefaultIgnorable(rune.Value)
            || IsNoncharacter(rune.Value)
            || rune.Value == 0xFFFD;                  // replacement character, from a lone surrogate

    /// <summary>
    /// Unicode's Default_Ignorable_Code_Point set (DerivedCoreProperties.txt). Much of it is also a
    /// format character; it is listed whole so it can be checked against the standard.
    /// </summary>
    private static bool IsDefaultIgnorable(int value)
        => value is 0x00AD                            // soft hyphen
            or 0x034F                                 // combining grapheme joiner
            or 0x061C                                 // Arabic letter mark
            or (>= 0x115F and <= 0x1160)              // Hangul choseong and jungseong fillers
            or (>= 0x17B4 and <= 0x17B5)              // Khmer inherent vowels
            or (>= 0x180B and <= 0x180F)              // Mongolian variation selectors, vowel separator
            or (>= 0x200B and <= 0x200F)              // zero-width space .. right-to-left mark
            or (>= 0x202A and <= 0x202E)              // bidi embedding and override
            or (>= 0x2060 and <= 0x206F)              // word joiner .. bidi isolates, deprecated formats
            or 0x3164                                 // Hangul filler
            or (>= 0xFE00 and <= 0xFE0F)              // variation selectors 1-16
            or 0xFEFF                                 // byte-order mark
            or 0xFFA0                                 // halfwidth Hangul filler
            or (>= 0xFFF0 and <= 0xFFF8)              // reserved as ignorable
            or (>= 0x1BCA0 and <= 0x1BCA3)            // shorthand format controls
            or (>= 0x1D173 and <= 0x1D17A)            // musical beam and slur controls
            or (>= 0xE0000 and <= 0xE0FFF);           // Tag characters, variation selectors 17-256

    /// <summary>U+FDD0-FDEF and the last two code points of every plane.</summary>
    private static bool IsNoncharacter(int value)
        => value is >= 0xFDD0 and <= 0xFDEF || (value & 0xFFFE) == 0xFFFE;

    private static bool IsAllowedWhitespace(Rune rune) => rune.Value is '\t' or '\r' or '\n';

    private static int CountLines(string text)
    {
        var lines = 1;
        foreach (var c in text)
        {
            if (c == '\n')
            {
                lines++;
            }
        }

        return lines;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRunRegex();
}
