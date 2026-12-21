using System.Text.RegularExpressions;

namespace DesktopCompanion.Core.Assistant;

/// <summary>
/// Flags clipboard text that must never leave the PC (keys, tokens, card / resident numbers,
/// passwords). Errs on the side of blocking: a false positive only costs one skipped bubble.
/// </summary>
public static class SensitiveContentDetector
{
    private static readonly (string Reason, Regex Pattern)[] Patterns =
    {
        ("개인 키", new Regex(@"-----BEGIN (?:[A-Z]+ )?PRIVATE KEY-----", RegexOptions.Compiled)),
        ("API 키", new Regex(@"\bsk-(?:ant-|proj-)?[A-Za-z0-9_\-]{20,}", RegexOptions.Compiled)),
        ("API 키", new Regex(@"\bAKIA[0-9A-Z]{16}\b", RegexOptions.Compiled)),
        ("API 키", new Regex(@"\b(?:ghp|gho|ghu|ghs|ghr)_[A-Za-z0-9]{30,}\b|\bgithub_pat_[A-Za-z0-9_]{30,}", RegexOptions.Compiled)),
        ("API 키", new Regex(@"\bxox[abprs]-[A-Za-z0-9\-]{10,}", RegexOptions.Compiled)),
        ("API 키", new Regex(@"\bAIza[0-9A-Za-z_\-]{35}\b", RegexOptions.Compiled)),
        ("인증 토큰", new Regex(@"\beyJ[A-Za-z0-9_\-]{8,}\.eyJ[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}", RegexOptions.Compiled)),
        ("주민등록번호", new Regex(@"(?<!\d)\d{2}(?:0[1-9]|1[0-2])(?:0[1-9]|[12]\d|3[01])\s?-\s?[1-8]\d{6}(?!\d)", RegexOptions.Compiled)),
        ("비밀번호", new Regex(@"(?im)^\s*(?:password|passwd|pwd|비밀번호|암호)\s*[:=]\s*\S+", RegexOptions.Compiled)),
        ("비밀번호", new Regex(@"(?i)\b(?:api[_-]?key|secret|access[_-]?token|client[_-]?secret)\s*[:=]\s*[""']?[A-Za-z0-9_\-./+]{12,}", RegexOptions.Compiled))
    };

    private static readonly Regex CardCandidate = new(@"(?<!\d)(?:\d[ \-]?){12,18}\d(?!\d)", RegexOptions.Compiled);

    /// <summary>
    /// Returns a short Korean label for the kind of secret found, or <c>null</c> when the text looks safe to send.
    /// </summary>
    public static string? Detect(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        for (int i = 0; i < Patterns.Length; i++)
        {
            if (Patterns[i].Pattern.IsMatch(text))
            {
                return Patterns[i].Reason;
            }
        }

        foreach (Match match in CardCandidate.Matches(text))
        {
            string digits = new(match.Value.Where(char.IsDigit).ToArray());
            if (digits.Length is >= 13 and <= 19 && PassesLuhn(digits))
            {
                return "카드 번호";
            }
        }

        if (LooksLikeStandalonePassword(text.Trim()))
        {
            return "비밀번호";
        }

        return null;
    }

    internal static bool PassesLuhn(string digits)
    {
        int sum = 0;
        bool doubleIt = false;
        for (int i = digits.Length - 1; i >= 0; i--)
        {
            int d = digits[i] - '0';
            if (doubleIt)
            {
                d *= 2;
                if (d > 9)
                {
                    d -= 9;
                }
            }

            sum += d;
            doubleIt = !doubleIt;
        }

        return sum % 10 == 0;
    }

    /// <summary>
    /// A single whitespace-free token of 10–128 chars mixing at least three of
    /// upper / lower / digit / symbol (and not a URL or path) is treated as a password.
    /// </summary>
    private static bool LooksLikeStandalonePassword(string token)
    {
        if (token.Length is < 10 or > 128)
        {
            return false;
        }

        if (token.Any(char.IsWhiteSpace) ||
            token.Contains("://", StringComparison.Ordinal) ||
            token.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ||
            token.Contains('\\') ||
            token.Count(c => c == '/') >= 2)
        {
            return false;
        }

        bool upper = false, lower = false, digit = false, symbol = false;
        foreach (char c in token)
        {
            if (char.IsUpper(c)) upper = true;
            else if (char.IsLower(c)) lower = true;
            else if (char.IsDigit(c)) digit = true;
            else symbol = true;
        }

        int classes = (upper ? 1 : 0) + (lower ? 1 : 0) + (digit ? 1 : 0) + (symbol ? 1 : 0);
        return classes >= 3 && digit;
    }
}
