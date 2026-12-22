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

    [Fact]
    public void Stage2WeatherAndAmbientSettings_HaveExpectedDefaultsAndMigrateLegacyWeatherFields()
    {
        CompanionSettings defaults = CompanionSettings.CreateDefault();
        Assert.Equal(1, defaults.SchemaVersion);
        Assert.Equal("dbz_goku_ssj", defaults.General.DefaultSkinId);
        Assert.True(defaults.Weather.Enabled);
        Assert.Equal("Seoul", defaults.Weather.CityName);
        Assert.Equal(37.5665, defaults.Weather.Latitude, precision: 4);
        Assert.Equal(126.9780, defaults.Weather.Longitude, precision: 4);
        Assert.Equal(15, defaults.Weather.RefreshMinutes);
        Assert.Equal(1.0, defaults.Weather.ParticleDensity, precision: 4);
        Assert.True(defaults.Weather.SnowAccumulationEnabled);
        Assert.Equal("Live", defaults.Weather.SimMode);

        Assert.True(defaults.Ambient.Enabled);
        Assert.Equal(85.0, defaults.Ambient.CpuHighThreshold, precision: 4);
        Assert.Equal(85.0, defaults.Ambient.MemoryHighThreshold, precision: 4);
        Assert.Equal(20, defaults.Ambient.BatteryLowThreshold);
        Assert.True(defaults.Ambient.ShowSystemHudBadge);

        const string legacyWeatherJson = """
        {
          "schemaVersion": 1,
          "weather": {
            "cityName": "Incheon",
            "rainDensity": 1.25,
            "snowAccumulation": false,
            "simulate": "snow",
            "cpuHighThresholdPercent": 80,
            "memoryHighThresholdPercent": 88,
            "batteryLowPercent": 25
          }
        }
        """;

        CompanionSettings migrated = SettingsMigrator.Deserialize(legacyWeatherJson);
        Assert.Equal("Incheon", migrated.Weather.CityName);
        Assert.Equal(1.25, migrated.Weather.ParticleDensity, precision: 4);
        Assert.False(migrated.Weather.SnowAccumulationEnabled);
        Assert.Equal("Snow", migrated.Weather.SimMode);
        Assert.Equal(80.0, migrated.Ambient.CpuHighThreshold, precision: 4);
        Assert.Equal(88.0, migrated.Ambient.MemoryHighThreshold, precision: 4);
        Assert.Equal(25, migrated.Ambient.BatteryLowThreshold);
    }

    [Fact]
    public void Deserialize_LegacyStage1SettingsJson_UpgradesStage2AndStage3EnabledModules()
    {
        const string stage1Json = """
        {
          "schemaVersion": 1,
          "general": {
            "defaultSkinId": "dbz_goku_ssj",
            "enabledModules": {
              "stage1Physics": true,
              "stage2Weather": false,
              "stage2Ambient": false,
              "stage3Vfx": false,
              "stage4ClipboardAssistant": false,
              "stage5AppPresenter": false
            }
          },
          "weather": {
            "cityName": "Seoul",
            "rainDensity": 1.0,
            "snowAccumulation": true,
            "simulate": "off"
          },
          "vfx": {
            "keyboardTriggersEnabled": true,
            "wasapiBeatEnabled": false,
            "globalCooldownSec": 1.2
          }
        }
        """;

        CompanionSettings migrated = SettingsMigrator.Deserialize(stage1Json);

        Assert.True(migrated.General.EnabledModules["stage1Physics"]);
        Assert.True(migrated.General.EnabledModules["stage2Weather"]);
        Assert.True(migrated.General.EnabledModules["stage2Ambient"]);
        Assert.True(migrated.General.EnabledModules["stage3Vfx"]);
        Assert.False(migrated.General.EnabledModules["stage4ClipboardAssistant"]);
        Assert.True(migrated.General.EnabledModules["stage5AppPresenter"]);
    }

    [Fact]
    public void Deserialize_Stage2SettingsJson_UpgradesStage3WhilePreservingExplicitStage2Disable()
    {
        const string stage2Json = """
        {
          "schemaVersion": 1,
          "general": {
            "enabledModules": {
              "stage1Physics": true,
              "stage2Weather": false,
              "stage2Ambient": true,
              "stage3Vfx": false
            }
          },
          "weather": {
            "simMode": "Live",
            "particleDensity": 1.0,
            "snowAccumulationEnabled": true
          },
          "ambient": {
            "enabled": true
          },
          "vfx": {
            "keyboardTriggersEnabled": true,
            "wasapiBeatEnabled": false,
            "globalCooldownSec": 1.2
          }
        }
        """;

        CompanionSettings migrated = SettingsMigrator.Deserialize(stage2Json);

        Assert.False(migrated.General.EnabledModules["stage2Weather"]);
        Assert.True(migrated.General.EnabledModules["stage2Ambient"]);
        Assert.True(migrated.General.EnabledModules["stage3Vfx"]);
    }

    [Fact]
    public void Deserialize_Stage3SettingsJson_PreservesExplicitStage3Disable()
    {
        const string stage3DisabledJson = """
        {
          "schemaVersion": 1,
          "general": {
            "enabledModules": {
              "stage1Physics": true,
              "stage2Weather": true,
              "stage2Ambient": true,
              "stage3Vfx": false
            }
          },
          "vfx": {
            "enabled": false,
            "enableKeyChordHook": true,
            "preset1Effect": "aot.thunder_spear"
          }
        }
        """;

        CompanionSettings migrated = SettingsMigrator.Deserialize(stage3DisabledJson);

        Assert.False(migrated.General.EnabledModules["stage3Vfx"]);
        Assert.False(migrated.Vfx.Enabled);
    }

    [Fact]
    public void Deserialize_Stage4SettingsJson_UpgradesLegacyStage5Placeholder()
    {
        const string stage4Json = """
        {
          "schemaVersion": 1,
          "general": {
            "enabledModules": {
              "stage1Physics": true,
              "stage4ClipboardAssistant": true,
              "stage5AppPresenter": false
            }
          },
          "presenter": {
            "enabled": false,
            "autoBriefOnSlideChange": true
          }
        }
        """;

        CompanionSettings migrated = SettingsMigrator.Deserialize(stage4Json);

        Assert.True(migrated.General.EnabledModules["stage4ClipboardAssistant"]);
        Assert.True(migrated.General.EnabledModules["stage5AppPresenter"]);
        Assert.True(migrated.Presenter.Enabled);
    }

    [Fact]
    public void Deserialize_Stage5SettingsJson_PreservesExplicitDisableAndClampsTts()
    {
        const string stage5Json = """
        {
          "schemaVersion": 1,
          "general": {
            "enabledModules": {
              "stage5AppPresenter": false
            }
          },
          "presenter": {
            "enabled": false,
            "enableComPptExtraction": true,
            "autoBriefOnAppSwitch": false,
            "ttsRate": 99,
            "ttsVolume": -20,
            "ttsDuckFactor": 0.001
          }
        }
        """;

        CompanionSettings migrated = SettingsMigrator.Deserialize(stage5Json);

        Assert.False(migrated.General.EnabledModules["stage5AppPresenter"]);
        Assert.False(migrated.Presenter.Enabled);
        Assert.Equal(5, migrated.Presenter.TtsRate);
        Assert.Equal(0, migrated.Presenter.TtsVolume);
        Assert.Equal(0.05, migrated.Presenter.TtsDuckFactor, precision: 4);
    }
}

public sealed class AiSettingsMigrationTests
{
    [Fact]
    public void AiSection_IsNormalized()
    {
        const string json = """
            {
              "schemaVersion": 1,
              "ai": {
                "provider": "OpenAI",
                "model": "  my-model  ",
                "bubbleAutoHideSeconds": 9999,
                "maxInputChars": 1,
                "requestTimeoutSeconds": 0,
                "responseLanguage": ""
              }
            }
            """;

        CompanionSettings settings = SettingsMigrator.Deserialize(json);

        Assert.Equal("openai", settings.Ai.Provider);
        Assert.Equal("my-model", settings.Ai.Model);
        Assert.Equal(300, settings.Ai.BubbleAutoHideSeconds);
        Assert.Equal(500, settings.Ai.MaxInputChars);
        Assert.Equal(5, settings.Ai.RequestTimeoutSeconds);
        Assert.Equal("ko", settings.Ai.ResponseLanguage);
    }

    [Fact]
    public void LegacyAiSection_GetsNewDefaults_AndUnknownProviderBecomesNone()
    {
        CompanionSettings settings = SettingsMigrator.Deserialize("""{ "ai": { "provider": "gemini" } }""");

        Assert.Equal("none", settings.Ai.Provider);
        Assert.Equal(4000, settings.Ai.MaxInputChars);
        Assert.Equal(30, settings.Ai.RequestTimeoutSeconds);
    }
}
