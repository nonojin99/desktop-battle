using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace DesktopCompanion.Core.Assistant.Secrets;

/// <summary>
/// Encrypts / decrypts small byte blobs. On Windows this is DPAPI (CurrentUser); tests use a fake.
/// Implementations throw <see cref="CryptographicException"/> when a blob cannot be decrypted.
/// </summary>
public interface IBytesProtector
{
    byte[] Protect(byte[] plaintext);

    byte[] Unprotect(byte[] protectedData);
}

/// <summary>
/// Named string secrets (API keys). Values never go into settings.json.
/// </summary>
public interface ISecretStore
{
    bool TryGet(string name, out string? value);

    void Set(string name, string value);

    bool Delete(string name);

    bool Exists(string name);
}

/// <summary>
/// One encrypted file per secret under a directory: <c>{name}.secret</c> = magic header + protected bytes.
/// Writes are atomic (temp file + move) and plaintext buffers are zeroed after use.
/// </summary>
public sealed class ProtectedFileSecretStore : ISecretStore
{
    private static readonly byte[] Magic = "DCS1"u8.ToArray();
    private static readonly Regex NamePattern = new(@"^[A-Za-z0-9._\-]{1,64}$", RegexOptions.Compiled);

    private readonly string _directory;
    private readonly IBytesProtector _protector;
    private readonly object _gate = new();

    public ProtectedFileSecretStore(string directory, IBytesProtector protector)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new ArgumentException("Directory required.", nameof(directory));
        }

        _directory = directory;
        _protector = protector ?? throw new ArgumentNullException(nameof(protector));
    }

    public bool TryGet(string name, out string? value)
    {
        value = null;
        string path = PathFor(name);

        lock (_gate)
        {
            if (!File.Exists(path))
            {
                return false;
            }

            byte[] plain = Array.Empty<byte>();
            try
            {
                byte[] blob = File.ReadAllBytes(path);
                if (blob.Length <= Magic.Length || !blob.AsSpan(0, Magic.Length).SequenceEqual(Magic))
                {
                    return false;
                }

                plain = _protector.Unprotect(blob[Magic.Length..]);
                value = Encoding.UTF8.GetString(plain);
                return true;
            }
            catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
            {
                // Copied from another Windows account / PC, or corrupt: treat as missing.
                return false;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plain);
            }
        }
    }

    public void Set(string name, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        string path = PathFor(name);
        byte[] plain = Encoding.UTF8.GetBytes(value);

        try
        {
            byte[] protectedBytes = _protector.Protect(plain);
            byte[] blob = new byte[Magic.Length + protectedBytes.Length];
            Magic.CopyTo(blob, 0);
            protectedBytes.CopyTo(blob, Magic.Length);

            lock (_gate)
            {
                Directory.CreateDirectory(_directory);
                string temp = path + ".tmp";
                File.WriteAllBytes(temp, blob);
                File.Move(temp, path, overwrite: true);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    public bool Delete(string name)
    {
        string path = PathFor(name);
        lock (_gate)
        {
            if (!File.Exists(path))
            {
                return false;
            }

            File.Delete(path);
            return true;
        }
    }

    public bool Exists(string name)
    {
        string path = PathFor(name);
        lock (_gate)
        {
            return File.Exists(path);
        }
    }

    private string PathFor(string name)
    {
        if (name is null || !NamePattern.IsMatch(name) || name.Contains("..", StringComparison.Ordinal))
        {
            throw new ArgumentException("Secret names may only use letters, digits, '.', '_' and '-' (max 64).", nameof(name));
        }

        return Path.Combine(_directory, name + ".secret");
    }
}

/// <summary>
/// Process-memory secret store for tests and for running without a protector.
/// </summary>
public sealed class InMemorySecretStore : ISecretStore
{
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

    public bool TryGet(string name, out string? value)
    {
        bool found = _values.TryGetValue(name, out string? v);
        value = v;
        return found;
    }

    public void Set(string name, string value) => _values[name] = value ?? throw new ArgumentNullException(nameof(value));

    public bool Delete(string name) => _values.Remove(name);

    public bool Exists(string name) => _values.ContainsKey(name);
}
