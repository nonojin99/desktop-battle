using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopCompanion.Shell;

internal sealed class SkinsCatalogDto
{
    public string DefaultSkinId { get; set; } = "dbz_goku_ssj";
    public List<SkinDefinition> Skins { get; set; } = new();
}

internal sealed class SkinDefinition
{
    public string Id { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Series { get; set; } = "dbz";
    public string SheetAsset { get; set; } = string.Empty;
    public string MetaAsset { get; set; } = string.Empty;
    public string AccentArgb { get; set; } = "#FFFFD54F";
    public string TravelStyle { get; set; } = "Teleport";
    public double DefaultScale { get; set; } = 1.0;
    public double FootAnchorRatio { get; set; } = 0.92;
    public Dictionary<string, string> IntentMap { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public bool PrefersTeleport => !TravelStyle.Equals("OdmWireZip", StringComparison.OrdinalIgnoreCase);

    public uint ParseAccentArgb()
    {
        string hex = AccentArgb.Trim().TrimStart('#');
        if (hex.Length == 6)
        {
            hex = "FF" + hex;
        }

        return uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint val)
            ? val
            : 0xFFFFD54Fu;
    }
}

internal sealed class SpriteSheetMeta
{
    public string Name { get; set; } = string.Empty;
    public int FrameWidth { get; set; } = 128;
    public int FrameHeight { get; set; } = 128;
    public List<SpriteAnimDef> Anims { get; set; } = new();
}

internal sealed class SpriteAnimDef
{
    public string Name { get; set; } = string.Empty;
    public int Row { get; set; }
    public int Frames { get; set; } = 1;
    public double Fps { get; set; } = 8.0;
    public bool Loop { get; set; } = true;
}

internal sealed class LoadedSpriteAnim
{
    public required SpriteAnimDef Def { get; init; }
    public required BitmapSource[] Frames { get; init; }
}

internal sealed class LoadedSkin
{
    public required SkinDefinition Definition { get; init; }
    public required SpriteSheetMeta Meta { get; init; }
    public required Dictionary<string, LoadedSpriteAnim> Animations { get; init; }

    public LoadedSpriteAnim ResolveAnimation(string intentKey)
    {
        if (Definition.IntentMap.TryGetValue(intentKey, out string? animName) &&
            Animations.TryGetValue(animName, out LoadedSpriteAnim? mapped))
        {
            return mapped;
        }

        if (Animations.TryGetValue(intentKey, out LoadedSpriteAnim? direct))
        {
            return direct;
        }

        if (Animations.TryGetValue("idle", out LoadedSpriteAnim? idle))
        {
            return idle;
        }

        return Animations.Values.First();
    }
}

/// <summary>
/// Parses skins.json and sprite sheet metadata from ResourceResolver, lazily decodes and caches
/// frozen frame bitmaps with alpha &lt; 24 clamped to 0 so layered CharacterWindow hit-testing
/// passes clicks cleanly through translucent halo edges.
/// </summary>
internal sealed class SkinLibrary
{
    private const byte AlphaHitThreshold = 24;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private readonly ResourceResolver _resources;
    private readonly Dictionary<string, SkinDefinition> _definitions = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<SkinDefinition> _orderedSkins = new();
    private readonly Dictionary<string, LoadedSkin> _loadedCache = new(StringComparer.OrdinalIgnoreCase);

    public string DefaultSkinId { get; private set; } = "dbz_goku_ssj";

    public IReadOnlyList<SkinDefinition> Skins => _orderedSkins;

    public SkinLibrary(ResourceResolver resources)
    {
        _resources = resources ?? throw new ArgumentNullException(nameof(resources));
        LoadCatalog();
    }

    private void LoadCatalog()
    {
        string json = _resources.ReadAllText("skins.json");
        SkinsCatalogDto catalog = JsonSerializer.Deserialize<SkinsCatalogDto>(json, JsonOptions)
            ?? throw new InvalidDataException("skins.json deserialized to null.");

        DefaultSkinId = string.IsNullOrWhiteSpace(catalog.DefaultSkinId) ? "dbz_goku_ssj" : catalog.DefaultSkinId;
        _definitions.Clear();
        _orderedSkins.Clear();

        foreach (SkinDefinition def in catalog.Skins)
        {
            if (string.IsNullOrWhiteSpace(def.Id))
            {
                continue;
            }

            _definitions[def.Id] = def;
            _orderedSkins.Add(def);
        }
    }

    public SkinDefinition GetDefinition(string? skinId)
    {
        if (!string.IsNullOrWhiteSpace(skinId) && _definitions.TryGetValue(skinId, out SkinDefinition? found))
        {
            return found;
        }

        if (_definitions.TryGetValue(DefaultSkinId, out SkinDefinition? defSkin))
        {
            return defSkin;
        }

        return _orderedSkins[0];
    }

    public LoadedSkin LoadSkin(string? skinId)
    {
        SkinDefinition def = GetDefinition(skinId);
        if (_loadedCache.TryGetValue(def.Id, out LoadedSkin? cached))
        {
            return cached;
        }

        string metaJson = _resources.ReadAllText(def.MetaAsset);
        SpriteSheetMeta meta = JsonSerializer.Deserialize<SpriteSheetMeta>(metaJson, JsonOptions)
            ?? throw new InvalidDataException($"Invalid sprite metadata: {def.MetaAsset}");

        WriteableBitmap clampedSheet = DecodeAndClampAlpha(def.SheetAsset);
        var animations = new Dictionary<string, LoadedSpriteAnim>(StringComparer.OrdinalIgnoreCase);

        int fw = Math.Max(1, meta.FrameWidth);
        int fh = Math.Max(1, meta.FrameHeight);

        foreach (SpriteAnimDef anim in meta.Anims)
        {
            int frameCount = Math.Max(1, anim.Frames);
            var frames = new BitmapSource[frameCount];
            int y = anim.Row * fh;

            for (int i = 0; i < frameCount; i++)
            {
                int x = i * fw;
                int cropX = Math.Clamp(x, 0, Math.Max(0, clampedSheet.PixelWidth - 1));
                int cropY = Math.Clamp(y, 0, Math.Max(0, clampedSheet.PixelHeight - 1));
                int cropW = Math.Clamp(fw, 1, clampedSheet.PixelWidth - cropX);
                int cropH = Math.Clamp(fh, 1, clampedSheet.PixelHeight - cropY);

                var crop = new CroppedBitmap(clampedSheet, new Int32Rect(cropX, cropY, cropW, cropH));
                crop.Freeze();
                frames[i] = crop;
            }

            animations[anim.Name] = new LoadedSpriteAnim
            {
                Def = anim,
                Frames = frames
            };
        }

        var loaded = new LoadedSkin
        {
            Definition = def,
            Meta = meta,
            Animations = animations
        };

        _loadedCache[def.Id] = loaded;
        return loaded;
    }

    /// <summary>
    /// Validates skins.json, defaultSkinId, and every skin's embedded PNG + JSON + intentMap
    /// without requiring GPU/window creation. Used by --selftest.
    /// </summary>
    public List<string> ValidateMetadataAndAssets()
    {
        var errors = new List<string>();

        if (!string.Equals(DefaultSkinId, "dbz_goku_ssj", StringComparison.Ordinal))
        {
            errors.Add($"Expected defaultSkinId 'dbz_goku_ssj', found '{DefaultSkinId}'.");
        }

        if (_orderedSkins.Count == 0)
        {
            errors.Add("skins.json contains zero skins.");
            return errors;
        }

        foreach (SkinDefinition def in _orderedSkins)
        {
            if (!_resources.Exists(def.SheetAsset))
            {
                errors.Add($"Missing sheet asset '{def.SheetAsset}' for skin '{def.Id}'.");
            }

            if (!_resources.Exists(def.MetaAsset))
            {
                errors.Add($"Missing meta asset '{def.MetaAsset}' for skin '{def.Id}'.");
                continue;
            }

            try
            {
                string metaJson = _resources.ReadAllText(def.MetaAsset);
                SpriteSheetMeta? meta = JsonSerializer.Deserialize<SpriteSheetMeta>(metaJson, JsonOptions);
                if (meta is null || meta.Anims.Count == 0)
                {
                    errors.Add($"Empty anims in '{def.MetaAsset}' for skin '{def.Id}'.");
                    continue;
                }

                var animNames = new HashSet<string>(meta.Anims.Select(a => a.Name), StringComparer.OrdinalIgnoreCase);
                foreach (KeyValuePair<string, string> kv in def.IntentMap)
                {
                    if (!animNames.Contains(kv.Value))
                    {
                        errors.Add($"Skin '{def.Id}' intent '{kv.Key}' maps to unknown anim '{kv.Value}'.");
                    }
                }
            }
            catch (Exception ex)
            {
                errors.Add($"Failed parsing '{def.MetaAsset}': {ex.Message}");
            }
        }

        return errors;
    }

    private WriteableBitmap DecodeAndClampAlpha(string assetFileName)
    {
        using Stream? stream = _resources.OpenStream(assetFileName)
            ?? throw new FileNotFoundException($"Sprite sheet asset not found: {assetFileName}", assetFileName);

        var decoder = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        BitmapSource source = decoder.Frames[0];

        if (source.Format != PixelFormats.Bgra32)
        {
            source = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0.0);
        }

        int width = source.PixelWidth;
        int height = source.PixelHeight;
        int stride = width * 4;
        byte[] pixels = new byte[stride * height];
        source.CopyPixels(pixels, stride, 0);

        // Clamp alpha < 24 to 0 so UpdateLayeredWindow OS hit-testing ignores translucent halos.
        for (int i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i + 3] < AlphaHitThreshold)
            {
                pixels[i] = 0;
                pixels[i + 1] = 0;
                pixels[i + 2] = 0;
                pixels[i + 3] = 0;
            }
        }

        var wb = new WriteableBitmap(width, height, 96.0, 96.0, PixelFormats.Bgra32, null);
        wb.WritePixels(new Int32Rect(0, 0, width, height), pixels, stride, 0);
        wb.Freeze();
        return wb;
    }
}
