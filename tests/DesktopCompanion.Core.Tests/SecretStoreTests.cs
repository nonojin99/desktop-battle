using System.Security.Cryptography;
using System.Text;
using DesktopCompanion.Core.Assistant.Secrets;
using Xunit;

namespace DesktopCompanion.Core.Tests;

/// <summary>Stand-in for DPAPI: reversible XOR, optionally failing like a blob from another Windows account.</summary>
internal sealed class FakeProtector : IBytesProtector
{
    public bool FailUnprotect { get; set; }

    public byte[] Protect(byte[] plaintext) => plaintext.Select(b => (byte)(b ^ 0x5A)).Reverse().ToArray();

    public byte[] Unprotect(byte[] protectedData)
    {
        if (FailUnprotect)
        {
            throw new CryptographicException("Key not valid for use in specified state.");
        }

        return Enumerable.Reverse(protectedData).Select(b => (byte)(b ^ 0x5A)).ToArray();
    }
}

public sealed class SecretStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dc-secrets-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void SetThenGet_RoundTrips()
    {
        var store = new ProtectedFileSecretStore(_dir, new FakeProtector());
        store.Set("llm.openai.apiKey", "secret-값-123");

        Assert.True(store.Exists("llm.openai.apiKey"));
        Assert.True(store.TryGet("llm.openai.apiKey", out string? value));
        Assert.Equal("secret-값-123", value);
    }

    [Fact]
    public void FileOnDisk_DoesNotContainPlaintext()
    {
        var store = new ProtectedFileSecretStore(_dir, new FakeProtector());
        store.Set("k", "PLAINTEXT-SECRET");

        byte[] raw = File.ReadAllBytes(Path.Combine(_dir, "k.secret"));
        Assert.DoesNotContain("PLAINTEXT-SECRET", Encoding.UTF8.GetString(raw));
        Assert.Equal("DCS1"u8.ToArray(), raw[..4]);
        Assert.False(File.Exists(Path.Combine(_dir, "k.secret.tmp")));
    }

    [Fact]
    public void Overwrite_ReplacesValue()
    {
        var store = new ProtectedFileSecretStore(_dir, new FakeProtector());
        store.Set("k", "one");
        store.Set("k", "two");
        Assert.True(store.TryGet("k", out string? value));
        Assert.Equal("two", value);
    }

    [Fact]
    public void Missing_ReturnsFalse()
    {
        var store = new ProtectedFileSecretStore(_dir, new FakeProtector());
        Assert.False(store.TryGet("nope", out string? value));
        Assert.Null(value);
        Assert.False(store.Delete("nope"));
    }

    [Fact]
    public void UndecryptableBlob_ReadsAsMissing()
    {
        var protector = new FakeProtector();
        var store = new ProtectedFileSecretStore(_dir, protector);
        store.Set("k", "v");
        protector.FailUnprotect = true;

        Assert.False(store.TryGet("k", out _));
    }

    [Fact]
    public void CorruptFile_ReadsAsMissing()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllBytes(Path.Combine(_dir, "k.secret"), new byte[] { 1, 2, 3, 4, 5, 6 });
        var store = new ProtectedFileSecretStore(_dir, new FakeProtector());

        Assert.False(store.TryGet("k", out _));
    }

    [Fact]
    public void Delete_RemovesFile()
    {
        var store = new ProtectedFileSecretStore(_dir, new FakeProtector());
        store.Set("k", "v");
        Assert.True(store.Delete("k"));
        Assert.False(store.Exists("k"));
    }

    [Theory]
    [InlineData("../evil")]
    [InlineData("a/b")]
    [InlineData("")]
    [InlineData("with space")]
    public void UnsafeNames_Throw(string name)
    {
        var store = new ProtectedFileSecretStore(_dir, new FakeProtector());
        Assert.Throws<ArgumentException>(() => store.Set(name, "v"));
    }
}
