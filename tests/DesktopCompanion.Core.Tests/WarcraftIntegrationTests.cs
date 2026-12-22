using System.Text.Json;
using DesktopCompanion.Core.Ambient;
using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Core.Vfx;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class WarcraftIntegrationTests
{
    [Theory]
    [InlineData("wc.deep_breath", VfxKind.DeepBreath, "sfx_wc_fire_breath.wav", "wc_vfx_fire_burst")]
    [InlineData("deep_breath", VfxKind.DeepBreath, "sfx_wc_fire_breath.wav", "wc_vfx_fire_burst")]
    [InlineData("wc.cataclysm", VfxKind.Cataclysm, "sfx_wc_cataclysm.wav", "wc_vfx_magma_crack")]
    [InlineData("cataclysm", VfxKind.Cataclysm, "sfx_wc_cataclysm.wav", "wc_vfx_magma_crack")]
    [InlineData("wc.metamorphosis", VfxKind.FelSlash, "sfx_wc_fel_slash.wav", "wc_vfx_fel_slash")]
    [InlineData("fel_slash", VfxKind.FelSlash, "sfx_wc_fel_slash.wav", "wc_vfx_fel_slash")]
    [InlineData("wc.dark_arrows", VfxKind.DarkArrows, "sfx_wc_dark_arrow.wav", "wc_vfx_dark_volley")]
    [InlineData("dark_arrows", VfxKind.DarkArrows, "sfx_wc_dark_arrow.wav", "wc_vfx_dark_volley")]
    public void VfxPresetCatalog_ResolvesWarcraftPresetsAndAliases(
        string key,
        VfxKind expectedKind,
        string expectedSfx,
        string expectedSprite)
    {
        Assert.True(VfxPresetCatalog.TryGet(key, out VfxPresetDefinition preset));
        Assert.Equal(expectedKind, preset.Kind);
        Assert.Equal(expectedSfx, preset.PrimarySfxKey);
        Assert.Equal(expectedSprite, preset.SpriteAssetKey);
        Assert.InRange(preset.MaxFlashIntensity, 0.0, VfxPresetCatalog.WcagMaxFlashIntensity);
    }

    [Fact]
    public void AmbientDirector_WarcraftSkin_UsesWarcraftSfxAndFlavor()
    {
        Assert.True(AmbientDirector.IsWarcraftSkin("wc_onyxia"));
        Assert.True(AmbientDirector.IsWarcraftSkin("wc_deathwing"));
        Assert.True(AmbientDirector.IsWarcraftSkin("wc_illidan"));
        Assert.True(AmbientDirector.IsWarcraftSkin("wc_sylvanas"));
        Assert.False(AmbientDirector.IsWarcraftSkin("dbz_goku_ssj"));
        Assert.False(AmbientDirector.IsWarcraftSkin("aot_scout_levi"));

        var director = new AmbientDirector(globalCooldownSec: 0.0);
        var clear = WeatherState.ClearDefault;
        var t0 = DateTimeOffset.UtcNow;

        // Baseline AC sample (ignored for edge detection)
        director.Evaluate(
            clear,
            new SystemMetrics(t0, 10, 10, 40, 6_000_000_000UL, 16_000_000_000UL, new BatteryInfo(true, 80, false, false, false, null), TimeSpan.Zero),
            "wc_onyxia");
        // AC plug-in edge -> Warcraft power burst
        var reaction = director.Evaluate(
            clear,
            new SystemMetrics(t0.AddSeconds(1), 10, 10, 40, 6_000_000_000UL, 16_000_000_000UL, new BatteryInfo(true, 80, true, true, false, null), TimeSpan.Zero),
            "wc_onyxia");

        Assert.Equal(AmbientReactionKind.PowerChargeBurst, reaction.Kind);
        Assert.Equal("sfx_wc_dragon_roar", reaction.SfxKey);
        Assert.Equal("wc.cataclysm", reaction.SuggestedVfx?.CustomEffectId);

        // Snow reaction -> banshee wail flavor for Warcraft skin
        var snow = WeatherState.ClearDefault with
        {
            Kind = WeatherKind.Snow,
            WmoCode = 73,
            Intensity = 0.7,
            TemperatureC = -2.0,
            SnowfallCmH = 1.5,
            ObservedAt = t0.AddSeconds(2),
            FetchedAt = t0.AddSeconds(2)
        };
        var snowReaction = director.Evaluate(
            snow,
            new SystemMetrics(t0.AddSeconds(2), 10, 10, 40, 6_000_000_000UL, 16_000_000_000UL, new BatteryInfo(true, 80, true, true, false, null), TimeSpan.Zero),
            "wc_sylvanas");
        Assert.Equal(AmbientReactionKind.SnowPlay, snowReaction.Kind);
        Assert.Equal("sfx_wc_banshee_wail", snowReaction.SfxKey);
    }

    [Fact]
    public void CompanionAssets_SkinsJsonContainsValidWarcraftSkinsAndDefaultIsGoku()
    {
        string repoRoot = FindRepoRoot();
        string assetsDir = Path.Combine(repoRoot, "src", "DesktopCompanion", "Assets");
        string skinsPath = Path.Combine(assetsDir, "skins.json");
        Assert.True(File.Exists(skinsPath), $"Missing skins.json at {skinsPath}");

        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(skinsPath));
        JsonElement root = doc.RootElement;
        Assert.Equal("dbz_goku_ssj", root.GetProperty("defaultSkinId").GetString());

        var skinIds = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (JsonElement skin in root.GetProperty("skins").EnumerateArray())
        {
            skinIds[skin.GetProperty("id").GetString()!] = skin;
        }

        foreach (string id in new[] { "wc_onyxia", "wc_deathwing", "wc_illidan", "wc_sylvanas" })
        {
            Assert.True(skinIds.TryGetValue(id, out JsonElement wcSkin), $"Missing skin {id}");
            Assert.Equal("wc", wcSkin.GetProperty("series").GetString());

            string sheetPath = Path.Combine(assetsDir, wcSkin.GetProperty("sheetAsset").GetString()!);
            string metaPath = Path.Combine(assetsDir, wcSkin.GetProperty("metaAsset").GetString()!);
            Assert.True(File.Exists(sheetPath), $"Missing sheet {sheetPath}");
            Assert.True(File.Exists(metaPath), $"Missing meta {metaPath}");

            using JsonDocument metaDoc = JsonDocument.Parse(File.ReadAllText(metaPath));
            var animNames = metaDoc.RootElement.GetProperty("anims")
                .EnumerateArray()
                .Select(a => a.GetProperty("name").GetString()!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (JsonProperty intent in wcSkin.GetProperty("intentMap").EnumerateObject())
            {
                string mapped = intent.Value.GetString()!;
                Assert.Contains(mapped, animNames);
            }
        }

        // Verify Warcraft VFX sheets and SFX files exist flat in Assets/
        foreach (string stem in new[] { "wc_vfx_fire_burst", "wc_vfx_fel_slash", "wc_vfx_dark_volley", "wc_vfx_magma_crack" })
        {
            Assert.True(File.Exists(Path.Combine(assetsDir, $"{stem}.png")));
            Assert.True(File.Exists(Path.Combine(assetsDir, $"{stem}.json")));
        }

        foreach (string sfx in new[]
        {
            "sfx_wc_dragon_roar.wav", "sfx_wc_fire_breath.wav", "sfx_wc_cataclysm.wav",
            "sfx_wc_fel_slash.wav", "sfx_wc_dark_arrow.wav", "sfx_wc_banshee_wail.wav"
        })
        {
            Assert.True(File.Exists(Path.Combine(assetsDir, sfx)), $"Missing {sfx}");
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "DesktopCompanion.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Could not locate repository root.");
    }
}
