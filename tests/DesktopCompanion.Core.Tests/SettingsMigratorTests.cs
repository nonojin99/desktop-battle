using DesktopCompanion.Core.Config;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class SettingsMigratorTests
{
    [Fact]
    public void DefaultSettings_UsesDbzGokuSsjSkinAnd14UniqueNonCollidingHotkeys()
    {
        CompanionSettings settings = CompanionSettings.CreateDefault();

        Assert.Equal(1, settings.SchemaVersion);
        Assert.Equal("dbz_goku_ssj", settings.General.DefaultSkinId);
        Assert.Single(settings.General.Characters);
        Assert.Equal("dbz_goku_ssj", settings.General.Characters[0].SkinId);
        Assert.True(settings.General.EnabledModules["stage1Physics"]);

        IReadOnlyDictionary<string, string> hotkeys = settings.Hotkeys.ToDictionary();
        Assert.Equal(14, hotkeys.Count);

        var distinctGestures = new HashSet<string>(hotkeys.Values, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(14, distinctGestures.Count);
        Assert.All(hotkeys.Values, g => Assert.False(string.IsNullOrWhiteSpace(g)));
    }

    [Fact]
    public void SerializeAndDeserialize_RoundTripPreservesAllSettings()
    {
        CompanionSettings original = CompanionSettings.CreateDefault();
        original.General.MasterVolume = 0.65;
        original.General.BgmMuted = true;
        original.Physics.GravityPxPerSec2 = 2100.0;
        original.Physics.MaxCharacters = 5;
        original.Weather.CityName = "Busan";
        original.Vfx.WasapiBeatEnabled = true;
        original.Ai.Provider = "openai";
        original.Presenter.Enabled = true;

        string json = SettingsMigrator.Serialize(original);
        CompanionSettings restored = SettingsMigrator.Deserialize(json);

        Assert.Equal(1, restored.SchemaVersion);
        Assert.Equal("dbz_goku_ssj", restored.General.DefaultSkinId);
        Assert.Equal(0.65, restored.General.MasterVolume, precision: 4);
        Assert.True(restored.General.BgmMuted);
        Assert.Equal(2100.0, restored.Physics.GravityPxPerSec2, precision: 4);
        Assert.Equal(5, restored.Physics.MaxCharacters);
        Assert.Equal("Busan", restored.Weather.CityName);
        Assert.True(restored.Vfx.WasapiBeatEnabled);
        Assert.Equal("openai", restored.Ai.Provider);
        Assert.True(restored.Presenter.Enabled);
        Assert.Equal(14, restored.Hotkeys.ToDictionary().Count);
    }

    [Fact]
    public void Deserialize_UnknownVersionMissingFieldsAndLegacyKeys_FallsBackSafelyPreservingDbzGokuSsj()
    {
        const string legacyPartialJson = """
        {
          "schemaVersion": 999,
          "general": {
            "defaultSkinId": "",
            "enabledModules": {
              "stage1Physics": true
            }
          },
          "stage1Physics": {
            "gravity": 2250,
            "walkSpeedDip": 95
          },
          "hotkeys": {
            "quit": ""
          }
        }
        """;

        CompanionSettings migrated = SettingsMigrator.Deserialize(legacyPartialJson);

        Assert.Equal(1, migrated.SchemaVersion);
        Assert.Equal("dbz_goku_ssj", migrated.General.DefaultSkinId);
        Assert.Equal(2250.0, migrated.Physics.GravityPxPerSec2, precision: 4);
        Assert.Equal(95.0, migrated.Physics.WalkSpeedPxPerSec, precision: 4);
        Assert.Equal("Ctrl+Alt+Q", migrated.Hotkeys.Quit);
        Assert.Equal(14, migrated.Hotkeys.ToDictionary().Values.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains("stage4ClipboardAssistant", migrated.General.EnabledModules.Keys);
        Assert.Contains("stage5AppPresenter", migrated.General.EnabledModules.Keys);
    }

    [Fact]
    public void Deserialize_CorruptOrEmptyJson_ReturnsSafeDefaults()
    {
        CompanionSettings fromCorrupt = SettingsMigrator.Deserialize("{ not valid json !!!");
        CompanionSettings fromEmpty = SettingsMigrator.Deserialize("   ");

        Assert.Equal("dbz_goku_ssj", fromCorrupt.General.DefaultSkinId);
        Assert.Equal(1, fromCorrupt.SchemaVersion);
        Assert.Equal("dbz_goku_ssj", fromEmpty.General.DefaultSkinId);
        Assert.Equal(14, fromEmpty.Hotkeys.ToDictionary().Count);
    }
}
