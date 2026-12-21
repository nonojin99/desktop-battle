using DesktopCompanion.Core.Assistant;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class ClipboardClassifierTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \r\n\t ")]
    public void Blank_IsEmpty(string? text)
    {
        Assert.Equal(ClipboardContentKind.Empty, ClipboardClassifier.Classify(text).Kind);
    }

    [Theory]
    [InlineData("https://github.com/nonojin99/desktop-battle")]
    [InlineData("www.example.com/path?q=1")]
    public void SingleLineLink_IsUrl(string text)
    {
        Assert.Equal(ClipboardContentKind.Url, ClipboardClassifier.Classify(text).Kind);
    }

    [Theory]
    [InlineData("Traceback (most recent call last):\n  File \"a.py\", line 3, in <module>\nKeyError: 'x'")]
    [InlineData("System.NullReferenceException: Object reference not set\n   at Foo.Bar() in C:\\a.cs:line 10")]
    [InlineData("Program.cs(12,5): error CS1002: ; expected")]
    [InlineData("npm ERR! code ERESOLVE")]
    public void StackTracesAndCompilerErrors_AreErrorLog(string text)
    {
        Assert.Equal(ClipboardContentKind.ErrorLog, ClipboardClassifier.Classify(text).Kind);
    }

    [Fact]
    public void ValidJsonObject_IsJson()
    {
        ClipboardSnapshot s = ClipboardClassifier.Classify("{\"a\": 1, \"b\": [true, null]}");
        Assert.Equal(ClipboardContentKind.Json, s.Kind);
        Assert.Equal("json", s.LanguageHint);
    }

    [Fact]
    public void BracesButInvalidJson_IsNotJson()
    {
        Assert.NotEqual(ClipboardContentKind.Json, ClipboardClassifier.Classify("{ not json }").Kind);
    }

    [Theory]
    [InlineData("12 * (3 + 4) / 2")]
    [InlineData("1,250 × 3")]
    public void Arithmetic_IsMath(string text)
    {
        Assert.Equal(ClipboardContentKind.Math, ClipboardClassifier.Classify(text).Kind);
    }

    [Theory]
    [InlineData("2026-12-19")]
    [InlineData("010 1234 5678")]
    public void NumbersWithoutOperatorsBetweenDigits_AreNotMath(string text)
    {
        Assert.NotEqual(ClipboardContentKind.Math, ClipboardClassifier.Classify(text).Kind);
    }

    [Theory]
    [InlineData("def add(a, b):\n    return a + b\n", "python")]
    [InlineData("public static int Add(int a, int b)\n{\n    return a + b;\n}", "csharp")]
    [InlineData("const total = items.map(x => x.price);\nconsole.log(total);", "javascript")]
    [InlineData("SELECT id, name FROM users WHERE id = 3", "sql")]
    public void SourceCode_IsCodeWithLanguageHint(string text, string language)
    {
        ClipboardSnapshot s = ClipboardClassifier.Classify(text);
        Assert.Equal(ClipboardContentKind.Code, s.Kind);
        Assert.Equal(language, s.LanguageHint);
    }

    [Fact]
    public void KoreanProse_IsKoreanText()
    {
        Assert.Equal(ClipboardContentKind.KoreanText, ClipboardClassifier.Classify("내일 오전 회의는 10시에 18L동에서 합니다.").Kind);
    }

    [Theory]
    [InlineData("The plasma etch rate depends on RF power and chamber pressure.")]
    [InlineData("明日の会議は十時からです。")]
    public void NonKoreanProse_IsForeignText(string text)
    {
        Assert.Equal(ClipboardContentKind.ForeignText, ClipboardClassifier.Classify(text).Kind);
    }

    [Fact]
    public void LongText_IsTruncatedToCap_AndKeepsOriginalLength()
    {
        string text = new('가', 5000);
        ClipboardSnapshot s = ClipboardClassifier.Classify(text, 1000);
        Assert.True(s.Truncated);
        Assert.Equal(1000, s.Text.Length);
        Assert.Equal(5000, s.OriginalLength);
    }

    [Fact]
    public void Truncation_DoesNotSplitSurrogatePair()
    {
        string text = new string('a', 99) + "😀" + new string('b', 200);
        ClipboardSnapshot s = ClipboardClassifier.Classify(text, 100);
        Assert.False(char.IsHighSurrogate(s.Text[^1]));
    }

    [Fact]
    public void CrLf_IsNormalizedAndTrimmed()
    {
        Assert.Equal("a\nb", ClipboardClassifier.Classify("  a\r\nb  ").Text);
    }
}
