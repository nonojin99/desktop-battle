using DesktopCompanion.Core.Config;
using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Core.Vfx;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class VfxRuleLoaderTests
{
    private static string LocateDefaultRulesJsonPath()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            string candidate = Path.Combine(dir.FullName, "src", "DesktopCompanion", "Assets", "vfx_rules.default.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException("Could not locate src/DesktopCompanion/Assets/vfx_rules.default.json from test output directory.");
    }

    [Fact]
    public void LoadFromFile_ActualDefaultJson_ParsesAll9RulesWithZeroWarnings()
    {
        string path = LocateDefaultRulesJsonPath();
        VfxRuleSet ruleSet = VfxRuleLoader.LoadFromFile(path);

        Assert.Equal(1, ruleSet.SchemaVersion);
        Assert.Equal(1.2, ruleSet.GlobalCooldownSec, precision: 4);
        Assert.Equal(1, ruleSet.MaxConcurrentCinematic);
        Assert.Empty(ruleSet.Warnings);
        Assert.Equal(9, ruleSet.Rules.Count);

        Dictionary<string, VfxRuleDefinition> byId = ruleSet.Rules.ToDictionary(r => r.Id, StringComparer.Ordinal);

        // 1-3: Hotkey / Preset rules
        VfxRuleDefinition spear = byId["hotkey_thunder_spear"];
        Assert.True(spear.Enabled);
        Assert.Equal(VfxTriggerType.Hotkey, spear.When.Type);
        Assert.Equal("Ctrl+Alt+1", spear.When.Keys);
        Assert.Equal(1, spear.When.PresetSlot);
        Assert.Equal("aot.thunder_spear", spear.EffectId);
        Assert.Equal(VfxAnchorKind.Cursor, spear.Anchor);
        Assert.Equal(VfxPriority.Cinematic, spear.Priority);
        Assert.Equal("sfx_aot_spear.wav", spear.SfxKey);
        Assert.Equal(1.5, spear.CooldownSec, precision: 4);

        VfxRuleDefinition kame = byId["hotkey_kamehameha"];
        Assert.Equal(VfxTriggerType.Hotkey, kame.When.Type);
        Assert.Equal("Ctrl+Alt+2", kame.When.Keys);
        Assert.Equal(2, kame.When.PresetSlot);
        Assert.Equal("dbz.kamehameha", kame.EffectId);
        Assert.Equal(VfxAnchorKind.Character, kame.Anchor);
        Assert.Equal(VfxPriority.Cinematic, kame.Priority);
        Assert.Equal("sfx_dbz_beam.wav", kame.SfxKey);
        Assert.Equal(2.0, kame.CooldownSec, precision: 4);

        VfxRuleDefinition slash = byId["hotkey_levi_slash"];
        Assert.Equal(VfxTriggerType.Hotkey, slash.When.Type);
        Assert.Equal("Ctrl+Alt+3", slash.When.Keys);
        Assert.Equal(3, slash.When.PresetSlot);
        Assert.Equal("aot.levi_slash_combo", slash.EffectId);
        Assert.Equal("sfx_aot_slash.wav", slash.SfxKey);

        // 4-5: KeyChord rules
        VfxRuleDefinition save = byId["save_sparkle"];
        Assert.Equal(VfxTriggerType.KeyChord, save.When.Type);
        Assert.Equal("Ctrl+S", save.When.Chord);
        Assert.NotNull(save.When.ParsedChord);
        Assert.Equal('S', save.When.ParsedChord!.Value.VirtualKey);
        Assert.True(save.When.ParsedChord.Value.Ctrl);
        Assert.Equal(1, save.When.RepeatCount);
        Assert.Equal(VfxAnchorKind.ForegroundWindowTop, save.Anchor);
        Assert.Equal(3.0, save.CooldownSec, precision: 4);

        VfxRuleDefinition undo = byId["undo_spam_teleport"];
        Assert.Equal(VfxTriggerType.KeyChord, undo.When.Type);
        Assert.Equal("Ctrl+Z", undo.When.Chord);
        Assert.NotNull(undo.When.ParsedChord);
        Assert.Equal('Z', undo.When.ParsedChord!.Value.VirtualKey);
        Assert.Equal(5, undo.When.RepeatCount);
        Assert.Equal(2.0, undo.When.WithinSec, precision: 4);
        Assert.Equal("dbz.instant_transmission", undo.EffectId);
        Assert.Equal(5.0, undo.CooldownSec, precision: 4);

        // 6-7: SystemAlert rules
        VfxRuleDefinition cpu = byId["cpu_high_aura"];
        Assert.Equal(VfxTriggerType.SystemAlert, cpu.When.Type);
        Assert.Equal(SystemAlert.CpuHigh, cpu.When.Alert);
        Assert.Equal(VfxPriority.Ambient, cpu.Priority);
        Assert.Equal(600.0, cpu.CooldownSec, precision: 4);

        VfxRuleDefinition ac = byId["ac_connected_lightning"];
        Assert.Equal(VfxTriggerType.SystemAlert, ac.When.Type);
        Assert.Equal(SystemAlert.AcConnected, ac.When.Alert);
        Assert.Equal(VfxPriority.Normal, ac.Priority);
        Assert.Equal(30.0, ac.CooldownSec, precision: 4);

        // 8: WindowEvent rule
        VfxRuleDefinition close = byId["window_close_steam"];
        Assert.Equal(VfxTriggerType.WindowEvent, close.When.Type);
        Assert.Equal(WindowTriggerEventKind.Destroyed, close.When.WindowEvent);
        Assert.Equal(200000.0, close.When.MinAreaPx, precision: 4);
        Assert.Equal(VfxAnchorKind.Window, close.Anchor);
        Assert.Equal("aot.steam_burst", close.EffectId);

        // 9: AudioBeat rule (opt-in disabled by default)
        VfxRuleDefinition beat = byId["audio_beat_shockwave"];
        Assert.False(beat.Enabled);
        Assert.Equal(VfxTriggerType.AudioBeat, beat.When.Type);
        Assert.Equal(0.6, beat.When.MinStrength, precision: 4);
        Assert.Equal("core.shockwave", beat.EffectId);
        Assert.Null(beat.SfxKey);

        // Every default rule effect ID must resolve cleanly in VfxPresetCatalog.
        Assert.All(ruleSet.Rules, r => Assert.True(VfxPresetCatalog.TryGet(r.EffectId, out _)));
    }

    [Theory]
    [InlineData("kamehameha", VfxKind.Kamehameha)]
    [InlineData("dbz.kamehameha", VfxKind.Kamehameha)]
    [InlineData("ssj_transform", VfxKind.SsjTransform)]
    [InlineData("thunder_spear", VfxKind.ThunderSpear)]
    [InlineData("aot.thunder_spear", VfxKind.ThunderSpear)]
    [InlineData("odm_slash", VfxKind.OdmSlash)]
    [InlineData("aot.levi_slash_combo", VfxKind.OdmSlash)]
    [InlineData("save_flash", VfxKind.SaveFlash)]
    [InlineData("core.save_sparkle", VfxKind.SaveFlash)]
    [InlineData("undo_shatter", VfxKind.UndoShatter)]
    [InlineData("dbz.instant_transmission", VfxKind.UndoShatter)]
    [InlineData("window_vanish", VfxKind.WindowVanish)]
    [InlineData("aot.steam_burst", VfxKind.WindowVanish)]
    [InlineData("beat_pulse", VfxKind.BeatPulse)]
    [InlineData("core.shockwave", VfxKind.BeatPulse)]
    [InlineData("power_burst", VfxKind.Aura)]
    public void VfxPresetCatalog_ResolvesAllLogicalPresetsWithinWcagFlashCap(string effectId, VfxKind expectedKind)
    {
        Assert.True(VfxPresetCatalog.TryGet(effectId, out VfxPresetDefinition preset));
        Assert.Equal(expectedKind, preset.Kind);
        Assert.True(preset.DurationSec > 0.0);
        Assert.InRange(preset.MaxFlashIntensity, 0.1, VfxPresetCatalog.WcagMaxFlashIntensity);
        Assert.NotEqual(0u, preset.AccentArgb);
    }

    [Fact]
    public void LoadFromJson_MalformedOrUnsafeRules_FallsBackSafelyAndSkipsInvalidChords()
    {
        VfxRuleSet corrupt = VfxRuleLoader.LoadFromJson("{ invalid json");
        Assert.True(corrupt.HasWarnings);
        Assert.Equal(9, corrupt.Rules.Count);

        const string unsafeRulesJson = """
        {
          "schemaVersion": 1,
          "rules": [
            { "id": "bad_escape", "when": { "type": "keyChord", "chord": "Ctrl+Esc" }, "effect": "kamehameha" },
            { "id": "bad_bare", "when": { "type": "keyChord", "chord": "S" }, "effect": "save_flash" },
            { "id": "good_save", "when": { "type": "keyChord", "chord": "Ctrl+S" }, "effect": "save_flash" },
            { "id": "good_save", "when": { "type": "keyChord", "chord": "Ctrl+S" }, "effect": "save_flash" }
          ]
        }
        """;

        VfxRuleSet parsed = VfxRuleLoader.LoadFromJson(unsafeRulesJson);
        Assert.Single(parsed.Rules);
        Assert.Equal("good_save", parsed.Rules[0].Id);
        Assert.Equal(3, parsed.Warnings.Count);
    }

    [Fact]
    public void Stage3Settings_DefaultsAndStage1LegacyBackfill_AreBackwardCompatible()
    {
        CompanionSettings defaults = CompanionSettings.CreateDefault();
        Assert.Equal(1, defaults.SchemaVersion);
        Assert.True(defaults.General.EnabledModules["stage3Vfx"]);
        Assert.True(defaults.Vfx.Enabled);
        Assert.True(defaults.Vfx.EnableKeyChordHook);
        Assert.True(defaults.Vfx.EnableWindowCloseVfx);
        Assert.True(defaults.Vfx.EnableSystemAlertVfx);
        Assert.False(defaults.Vfx.EnableAudioBeatVfx);
        Assert.Equal(1.2, defaults.Vfx.GlobalCooldownSeconds, precision: 4);
        Assert.Equal(4, defaults.Vfx.MaxConcurrentEffects);
        Assert.Equal(1.0, defaults.Vfx.IntensityScale, precision: 4);
        Assert.False(defaults.Vfx.ReduceFlashing);
        Assert.Equal(1.45, defaults.Vfx.BeatSensitivity, precision: 4);
        Assert.False(string.IsNullOrWhiteSpace(defaults.Vfx.Preset1Effect));
        Assert.False(string.IsNullOrWhiteSpace(defaults.Vfx.Preset2Effect));
        Assert.False(string.IsNullOrWhiteSpace(defaults.Vfx.Preset3Effect));

        // Simulate a Stage 1/2 persisted settings.json without stage3Vfx key and with legacy vfx keys.
        const string legacyStage2Json = """
        {
          "schemaVersion": 1,
          "general": {
            "enabledModules": {
              "stage1Physics": true,
              "stage2Weather": true
            }
          },
          "vfx": {
            "keyboardTriggersEnabled": false,
            "wasapiBeatEnabled": true,
            "globalCooldownSec": 2.5
          }
        }
        """;

        CompanionSettings migrated = SettingsMigrator.Deserialize(legacyStage2Json);
        Assert.Equal(1, migrated.SchemaVersion);
        Assert.True(migrated.General.EnabledModules["stage3Vfx"]);
        Assert.False(migrated.Vfx.EnableKeyChordHook);
        Assert.True(migrated.Vfx.EnableAudioBeatVfx);
        Assert.Equal(2.5, migrated.Vfx.GlobalCooldownSeconds, precision: 4);
        Assert.Equal(4, migrated.Vfx.MaxConcurrentEffects);
    }
}
