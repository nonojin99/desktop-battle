using System.IO;
using System.Reflection;

namespace DesktopCompanion.Shell;

/// <summary>
/// Resolves flat embedded assets (DesktopCompanion.Assets.&lt;filename&gt;) with optional
/// side-by-side disk override under &lt;AppBaseDir&gt;/Assets/&lt;filename&gt;.
/// </summary>
internal sealed class ResourceResolver
{
    private const string EmbeddedPrefix = "DesktopCompanion.Assets.";

    private readonly Assembly _assembly;
    private readonly Dictionary<string, string> _embeddedByFileName;
    private readonly string _overrideAssetsDir;

    public ResourceResolver(Assembly? assembly = null)
    {
        _assembly = assembly ?? typeof(ResourceResolver).Assembly;
        _overrideAssetsDir = Path.Combine(AppContext.BaseDirectory, "Assets");
        _embeddedByFileName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (string name in _assembly.GetManifestResourceNames())
        {
            if (name.StartsWith(EmbeddedPrefix, StringComparison.OrdinalIgnoreCase))
            {
                string fileName = name[EmbeddedPrefix.Length..];
                _embeddedByFileName[fileName] = name;
            }
        }
    }

    public IReadOnlyCollection<string> EmbeddedFileNames => _embeddedByFileName.Keys;

    public bool Exists(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        string overridePath = Path.Combine(_overrideAssetsDir, fileName);
        if (File.Exists(overridePath))
        {
            return true;
        }

        return _embeddedByFileName.ContainsKey(fileName);
    }

    public Stream? OpenStream(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

        string overridePath = Path.Combine(_overrideAssetsDir, fileName);
        if (File.Exists(overridePath))
        {
            return File.OpenRead(overridePath);
        }

        if (_embeddedByFileName.TryGetValue(fileName, out string? resourceName))
        {
            return _assembly.GetManifestResourceStream(resourceName);
        }

        return null;
    }

    public string ReadAllText(string fileName)
    {
        using Stream? stream = OpenStream(fileName)
            ?? throw new FileNotFoundException($"Asset not found: {fileName}", fileName);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public byte[] ReadAllBytes(string fileName)
    {
        using Stream? stream = OpenStream(fileName)
            ?? throw new FileNotFoundException($"Asset not found: {fileName}", fileName);
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }
}
