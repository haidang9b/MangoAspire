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
    /// Zero-width, word-joiner, bidirectional-override/isolate marks, the byte-order mark, Tag
    /// characters and variation selectors. All of these render as nothing, and all of them survive
    /// into the token stream - which is exactly what makes them useful for hiding an instruction
    /// from whoever reads the message. Tag characters spell ASCII invisibly, and a run of variation
    /// selectors can carry any bytes after an emoji.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Also U+FFFD, because that is what a lone surrogate decodes to: half a character is not
    /// text, and in a typed message the replacement character only ever marks corrupted input.
    /// </para>
    /// <para>
    /// Compared as code points rather than character literals so this file stays pure ASCII.
    /// A source file that contains the characters it rejects is one careless copy-paste away
    /// from smuggling them somewhere else. Shared with <c>UntrustedText</c>, so the layers that
    /// reject, strip and compare text cannot disagree about what is invisible.
    /// </para>
    /// </remarks>
    internal static bool IsInvisible(Rune rune)
        => rune.Value is (>= 0x200B and <= 0x200F)   // zero-width space .. right-to-left mark
            or (>= 0x202A and <= 0x202E)              // bidi embedding and override
            or (>= 0x2060 and <= 0x2064)              // word joiner .. invisible plus
            or (>= 0x2066 and <= 0x2069)              // bidi isolates
            or (>= 0xFE00 and <= 0xFE0F)              // variation selectors 1-16
            or 0xFEFF                                 // byte-order mark
            or 0xFFFD                                 // replacement character, from a lone surrogate
            or (>= 0xE0000 and <= 0xE007F)            // Tag characters
            or (>= 0xE0100 and <= 0xE01EF);           // variation selectors 17-256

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
