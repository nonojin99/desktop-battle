using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DesktopCompanion.Core.Assistant;

/// <summary>
/// Coarse kind of copied text, used to pick the quick actions offered in the speech bubble.
/// </summary>
public enum ClipboardContentKind
{
    Empty = 0,
    Url = 1,
    ErrorLog = 2,
    Json = 3,
    Code = 4,
    Math = 5,
    ForeignText = 6,
    KoreanText = 7,
    PlainText = 8
}

/// <summary>
/// Normalized, length-capped clipboard text plus its detected kind.
/// <see cref="Text"/> is what may be sent to an LLM; it never exceeds the configured cap.
/// </summary>
public sealed record ClipboardSnapshot(
    string Text,
    ClipboardContentKind Kind,
    bool Truncated,
    int OriginalLength,
    string? LanguageHint = null)
{
    public static ClipboardSnapshot Empty { get; } = new(string.Empty, ClipboardContentKind.Empty, false, 0);
}

/// <summary>
/// Pure, allocation-light heuristics that classify copied text (URL, error log, JSON, code,
/// arithmetic, Korean / non-Korean prose). No I/O, safe to unit test on any OS.
/// </summary>
public static class ClipboardClassifier
{
    public const int DefaultMaxChars = 4000;

    private static readonly Regex UrlRegex = new(
        @"^(https?://|www\.)[^\s]+$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex[] ErrorPatterns =
    {
        new(@"Traceback \(most recent call last\)", RegexOptions.CultureInvariant | RegexOptions.Compiled),
        new(@"^\s+at\s+[\w$.<>`\[\]]+[.(]", RegexOptions.Multiline | RegexOptions.CultureInvariant | RegexOptions.Compiled),
        new(@"\b[A-Z]\w*(Exception|Error)\b(:|\s+was thrown)", RegexOptions.CultureInvariant | RegexOptions.Compiled),
        new(@"\berror\s+[A-Z]{1,4}\d{3,5}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled),
        new(@"^(npm ERR!|FATAL|Fatal error:|panic:|thread '.*' panicked at)", RegexOptions.Multiline | RegexOptions.CultureInvariant | RegexOptions.Compiled),
        new(@"Segmentation fault|Unhandled exception|NullReferenceException|Stack trace:", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled)
    };

    private static readonly Regex MathRegex = new(
        @"^[\d\s.,+\-*/×÷^%()=]+$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // Dates (2026-12-19, 12/19/2026) and phone numbers (010-1234-5678) look like arithmetic but are not.
    private static readonly Regex DateOrPhoneRegex = new(
        @"^(\d{4}[-/.]\d{1,2}[-/.]\d{1,2}|\d{1,2}[-/.]\d{1,2}[-/.]\d{2,4}|0\d{1,2}-\d{3,4}-\d{4})$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly (string Language, Regex Pattern)[] CodeHints =
    {
        ("python", new Regex(@"^\s*(def |class \w+.*:|import \w+|from \w+(\.\w+)* import |if __name__ ==|elif |print\()", RegexOptions.Multiline | RegexOptions.Compiled)),
        ("csharp", new Regex(@"\b(public|private|internal|protected)\s+(static\s+|sealed\s+|async\s+|override\s+)*[\w<>\[\],]+\s+\w+\s*[({]|\busing\s+System|\bnamespace\s+\w+|\bvar\s+\w+\s*=\s*new\b", RegexOptions.Compiled)),
        ("javascript", new Regex(@"\b(function\s+\w*\s*\(|const\s+\w+\s*=|let\s+\w+\s*=|=>\s*[{(]|console\.log\(|require\(|export\s+(default|const|function))", RegexOptions.Compiled)),
        ("sql", new Regex(@"\b(SELECT\s+.+\s+FROM|INSERT\s+INTO|UPDATE\s+\w+\s+SET|CREATE\s+TABLE|DELETE\s+FROM)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)),
        ("cpp", new Regex(@"#include\s*[<""]|\bstd::|\bint\s+main\s*\(", RegexOptions.Compiled)),
        ("html", new Regex(@"<(html|div|span|body|head|script|style)\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled))
    };

    /// <summary>
    /// Normalizes line endings, trims, caps length at <paramref name="maxChars"/> and classifies the text.
    /// </summary>
    public static ClipboardSnapshot Classify(string? raw, int maxChars = DefaultMaxChars)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return ClipboardSnapshot.Empty;
        }

        string normalized = raw.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();
        if (normalized.Length == 0)
        {
            return ClipboardSnapshot.Empty;
        }

        int cap = Math.Max(64, maxChars);
        int originalLength = normalized.Length;
        bool truncated = false;
        string text = normalized;
        if (text.Length > cap)
        {
            int cut = cap;
            if (char.IsHighSurrogate(text[cut - 1]))
            {
                cut--;
            }

            text = text[..cut];
            truncated = true;
        }

        (ClipboardContentKind kind, string? hint) = DetectKind(text, truncated);
        return new ClipboardSnapshot(text, kind, truncated, originalLength, hint);
    }

    private static (ClipboardContentKind Kind, string? Hint) DetectKind(string text, bool truncated)
    {
        bool singleLine = text.IndexOf('\n') < 0;

        if (singleLine && UrlRegex.IsMatch(text))
        {
            return (ClipboardContentKind.Url, null);
        }

        for (int i = 0; i < ErrorPatterns.Length; i++)
        {
            if (ErrorPatterns[i].IsMatch(text))
            {
                return (ClipboardContentKind.ErrorLog, null);
            }
        }

        if (!truncated && LooksLikeJson(text))
        {
            return (ClipboardContentKind.Json, "json");
        }

        if (text.Length <= 200 && MathRegex.IsMatch(text) && !DateOrPhoneRegex.IsMatch(text) && ContainsOperatorBetweenDigits(text))
        {
            return (ClipboardContentKind.Math, null);
        }

        string? language = DetectCodeLanguage(text);
        if (language is not null)
        {
            return (ClipboardContentKind.Code, language);
        }

        (int hangul, int letters) = CountLetters(text);
        if (letters == 0)
        {
            return (ClipboardContentKind.PlainText, null);
        }

        double hangulRatio = hangul / (double)letters;
        if (hangulRatio >= 0.3)
        {
            return (ClipboardContentKind.KoreanText, "ko");
        }

        return (ClipboardContentKind.ForeignText, null);
    }

    private static bool LooksLikeJson(string text)
    {
        char first = text[0];
        char last = text[^1];
        if (!((first == '{' && last == '}') || (first == '[' && last == ']')))
        {
            return false;
        }

        try
        {
            using JsonDocument _ = JsonDocument.Parse(text);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool ContainsOperatorBetweenDigits(string text)
    {
        bool seenDigit = false;
        bool operatorAfterDigit = false;
        foreach (char c in text)
        {
            if (char.IsDigit(c))
            {
                if (operatorAfterDigit)
                {
                    return true;
                }

                seenDigit = true;
            }
            else if (seenDigit && c is '+' or '-' or '*' or '/' or '×' or '÷' or '^' or '%')
            {
                operatorAfterDigit = true;
            }
        }

        return false;
    }

    private static string? DetectCodeLanguage(string text)
    {
        string? best = null;
        int bestScore = 0;
        for (int i = 0; i < CodeHints.Length; i++)
        {
            int score = CodeHints[i].Pattern.Matches(text).Count;
            if (score > bestScore)
            {
                bestScore = score;
                best = CodeHints[i].Language;
            }
        }

        if (best is not null)
        {
            return best;
        }

        // Generic structural signal: several lines ending in ; { } with indentation.
        string[] lines = text.Split('\n');
        if (lines.Length < 3)
        {
            return null;
        }

        int structural = 0;
        foreach (string line in lines)
        {
            string t = line.TrimEnd();
            if (t.EndsWith(';') || t.EndsWith('{') || t.EndsWith('}'))
            {
                structural++;
            }
        }

        return structural * 2 >= lines.Length ? "code" : null;
    }

    private static (int Hangul, int Letters) CountLetters(string text)
    {
        int hangul = 0;
        int letters = 0;
        foreach (Rune rune in text.EnumerateRunes())
        {
            if (!Rune.IsLetter(rune))
            {
                continue;
            }

            letters++;
            int v = rune.Value;
            if ((v >= 0xAC00 && v <= 0xD7A3) || (v >= 0x1100 && v <= 0x11FF) || (v >= 0x3130 && v <= 0x318F))
            {
                hangul++;
            }
        }

        return (hangul, letters);
    }
}
