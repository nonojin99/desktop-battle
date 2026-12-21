using DesktopCompanion.Core.Assistant;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class SensitiveContentDetectorTests
{
    [Theory]
    [InlineData("-----BEGIN OPENSSH PRIVATE KEY-----\nabc\n-----END OPENSSH PRIVATE KEY-----", "개인 키")]
    [InlineData("my key is sk-proj-AbCdEfGhIjKlMnOpQrStUvWx12", "API 키")]
    [InlineData("AKIAIOSFODNN7EXAMPLE", "API 키")]
    [InlineData("ghp_abcdefghijklmnopqrstuvwxyz0123456789", "API 키")]
    [InlineData("eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dozjgNryP4J3jVmNHl0w5N_XgL0n3I9PlFUP0THsR8U", "인증 토큰")]
    [InlineData("주민번호 900101-1234567 입니다", "주민등록번호")]
    [InlineData("password: hunter2", "비밀번호")]
    [InlineData("api_key = \"abcd1234efgh5678ijkl\"", "비밀번호")]
    [InlineData("카드 4111 1111 1111 1111 로 결제", "카드 번호")]
    [InlineData("Tr0ub4dor&3xK", "비밀번호")]
    public void Secrets_AreDetected(string text, string reason)
    {
        Assert.Equal(reason, SensitiveContentDetector.Detect(text));
    }

    [Theory]
    [InlineData("내일 오전 회의는 10시입니다.")]
    [InlineData("https://github.com/nonojin99/desktop-battle/pull/12")]
    [InlineData("public static int Add(int a, int b) => a + b;")]
    [InlineData("주문번호 1234 5678 9012 3456")]
    [InlineData("hello")]
    [InlineData("C:\\Users\\Howon\\Documents\\Report2026.xlsx")]
    public void OrdinaryText_IsNotFlagged(string text)
    {
        Assert.Null(SensitiveContentDetector.Detect(text));
    }

    [Theory]
    [InlineData("4111111111111111", true)]
    [InlineData("4111111111111112", false)]
    public void Luhn_Works(string digits, bool expected)
    {
        Assert.Equal(expected, SensitiveContentDetector.PassesLuhn(digits));
    }
}
