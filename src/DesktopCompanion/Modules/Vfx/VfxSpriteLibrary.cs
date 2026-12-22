using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;
using DesktopCompanion.Shell;

namespace DesktopCompanion.Modules.Vfx;

/// <summary>
/// Pre-sliced, frozen VFX sprite sheet loaded at startup for zero-allocation per-frame rendering.
/// </summary>
internal sealed class LoadedVfxSheet
{
    public required string AssetKey { get; init; }
    public required int FrameWidth { get; init; }
    public required int FrameHeight { get; init; }
    public required Dictionary<string, LoadedSpriteAnim> Animations { get; init; }
    public required LoadedSpriteAnim DefaultAnimation { get; init; }

    public LoadedSpriteAnim ResolveAnimation(string? animName)
    {
        if (!string.IsNullOrWhiteSpace(animName) &&
            Animations.TryGetValue(animName, out LoadedSpriteAnim? found))
        {
            return found;
        }

        return DefaultAnimation;
    }
}

/// <summary>
/// Pre-loads and pre-slices all 8 embedded Stage 3 VFX sprite sheets at startup using their
/// companion metadata JSON files and freezes every sliced <see cref="BitmapSource"/> so
/// rendering incurs zero per-frame <see cref="CroppedBitmap"/> allocations.
/// </summary>
internal sealed class VfxSpriteLibrary
{
    internal static readonly string[] BuiltInSheetKeys =
    {
        "dbz_vfx_clash_spark",
        "dbz_vfx_explosion",
        "dbz_vfx_ghost",
        "aot_vfx_explosion",
        "aot_vfx_slash",
        "aot_vfx_spark",
        "aot_vfx_steam",
        "aot_vfx_thunder_spear",
        "wc_vfx_fire_burst",
        "wc_vfx_fel_slash",
        "wc_vfx_dark_volley",
        "wc_vfx_magma_crack"
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private readonly Dictionary<string, LoadedVfxSheet> _sheets = new(StringComparer.OrdinalIgnoreCase);

    public int LoadedSheetCount => _sheets.Count;

    public VfxSpriteLibrary(ResourceResolver resources)
    {
        ArgumentNullException.ThrowIfNull(resources);
        PreloadAll(resources);
    }

    public bool TryGetSheet(string? assetKey, out LoadedVfxSheet sheet)
    {
        if (!string.IsNullOrWhiteSpace(assetKey) &&
            _sheets.TryGetValue(assetKey, out LoadedVfxSheet? found))
        {
            sheet = found;
            return true;
        }

        sheet = null!;
        return false;
    }

    /// <summary>
    /// Returns a pre-frozen frame for the given normalized phase progress (0..1) without allocating.
    /// </summary>
    public BitmapSource? GetFrameByProgress(
        string assetKey,
        string? animName,
        double normalizedProgress,
        out int frameWidth,
        out int frameHeight)
    {
        if (!TryGetSheet(assetKey, out LoadedVfxSheet sheet))
        {
            frameWidth = 0;
            frameHeight = 0;
            return null;
        }

        frameWidth = sheet.FrameWidth;
        frameHeight = sheet.FrameHeight;

        LoadedSpriteAnim anim = sheet.ResolveAnimation(animName);
        int count = anim.Frames.Length;
        if (count == 0)
        {
            return null;
        }

        double clamped = double.IsFinite(normalizedProgress) ? Math.Clamp(normalizedProgress, 0.0, 0.9999) : 0.0;
        int index = Math.Clamp((int)(clamped * count), 0, count - 1);
        return anim.Frames[index];
    }

    /// <summary>
    /// Returns a pre-frozen frame using authored FPS and loop semantics without allocating.
    /// </summary>
    public BitmapSource? GetFrameByTime(
        string assetKey,
        string? animName,
        double elapsedSec,
        out int frameWidth,
        out int frameHeight)
    {
        if (!TryGetSheet(assetKey, out LoadedVfxSheet sheet))
        {
            frameWidth = 0;
            frameHeight = 0;
            return null;
        }

        frameWidth = sheet.FrameWidth;
        frameHeight = sheet.FrameHeight;

        LoadedSpriteAnim anim = sheet.ResolveAnimation(animName);
        int count = anim.Frames.Length;
        if (count == 0)
        {
            return null;
        }

        double fps = Math.Max(1.0, anim.Def.Fps);
        double t = double.IsFinite(elapsedSec) ? Math.Max(0.0, elapsedSec) : 0.0;
        int rawIndex = (int)(t * fps);
        int index = anim.Def.Loop
            ? rawIndex % count
            : Math.Clamp(rawIndex, 0, count - 1);
        return anim.Frames[index];
    }

    private void PreloadAll(ResourceResolver resources)
    {
        for (int i = 0; i < BuiltInSheetKeys.Length; i++)
        {
            string key = BuiltInSheetKeys[i];
            try
            {
                LoadedVfxSheet? sheet = LoadSheet(resources, key);
                if (sheet is not null)
                {
                    _sheets[key] = sheet;
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"VfxSpriteLibrary failed to preload '{key}': {ex.Message}");
            }
        }

        Log.Info($"VfxSpriteLibrary preloaded {_sheets.Count}/{BuiltInSheetKeys.Length} VFX sprite sheets.");
    }

    private static LoadedVfxSheet? LoadSheet(ResourceResolver resources, string key)
    {
        string pngName = key + ".png";
        string jsonName = key + ".json";

        if (!resources.Exists(pngName) || !resources.Exists(jsonName))
        {
            Log.Warn($"VfxSpriteLibrary missing embedded asset pair for '{key}'.");
            return null;
        }

        string metaJson = resources.ReadAllText(jsonName);
        SpriteSheetMeta? meta = JsonSerializer.Deserialize<SpriteSheetMeta>(metaJson, JsonOptions);
        if (meta is null || meta.Anims.Count == 0)
        {
            Log.Warn($"VfxSpriteLibrary invalid metadata JSON for '{key}'.");
            return null;
        }

        using Stream? pngStream = resources.OpenStream(pngName);
        if (pngStream is null)
        {
            return null;
        }

        var decoder = new PngBitmapDecoder(pngStream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        BitmapSource sheetBitmap = decoder.Frames[0];
        if (sheetBitmap.CanFreeze && !sheetBitmap.IsFrozen)
        {
            sheetBitmap.Freeze();
        }

        int fw = Math.Max(1, meta.FrameWidth);
        int fh = Math.Max(1, meta.FrameHeight);
        var animations = new Dictionary<string, LoadedSpriteAnim>(StringComparer.OrdinalIgnoreCase);
        LoadedSpriteAnim? defaultAnim = null;

        for (int a = 0; a < meta.Anims.Count; a++)
        {
            SpriteAnimDef animDef = meta.Anims[a];
            int frameCount = Math.Max(1, animDef.Frames);
            var frames = new BitmapSource[frameCount];
            int y = animDef.Row * fh;

            for (int f = 0; f < frameCount; f++)
            {
                int x = f * fw;
                int cropX = Math.Clamp(x, 0, Math.Max(0, sheetBitmap.PixelWidth - 1));
                int cropY = Math.Clamp(y, 0, Math.Max(0, sheetBitmap.PixelHeight - 1));
                int cropW = Math.Clamp(fw, 1, sheetBitmap.PixelWidth - cropX);
                int cropH = Math.Clamp(fh, 1, sheetBitmap.PixelHeight - cropY);

                var cropped = new CroppedBitmap(sheetBitmap, new Int32Rect(cropX, cropY, cropW, cropH));
                cropped.Freeze();
                frames[f] = cropped;
            }

            var loadedAnim = new LoadedSpriteAnim
            {
                Def = animDef,
                Frames = frames
            };

            animations[animDef.Name] = loadedAnim;
            defaultAnim ??= loadedAnim;
        }

        if (defaultAnim is null)
        {
            return null;
        }

        return new LoadedVfxSheet
        {
            AssetKey = key,
            FrameWidth = fw,
            FrameHeight = fh,
            Animations = animations,
            DefaultAnimation = defaultAnim
        };
    }
}
