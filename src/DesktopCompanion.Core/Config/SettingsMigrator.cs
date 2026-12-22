using System.Text.Json;
using System.Text.Json.Serialization;
using DesktopCompanion.Core.Weather;

namespace DesktopCompanion.Core.Config;

/// <summary>
/// Safe JSON serializer, deserializer, and schema migrator for <see cref="CompanionSettings"/>.
/// Guarantees valid defaults (including DefaultSkinId = "dbz_goku_ssj") even when given
/// partial, corrupt, legacy, or future-version JSON payloads.
/// </summary>
public static class SettingsMigrator
{
    public const int CurrentSchemaVersion = CompanionSettings.CurrentSchemaVersion;

    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    public static string Serialize(CompanionSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Normalize(settings);
        return JsonSerializer.Serialize(settings, JsonOptions);
    }

    public static CompanionSettings Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return CompanionSettings.CreateDefault();
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            });

            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return CompanionSettings.CreateDefault();
            }

            CompanionSettings? parsed = JsonSerializer.Deserialize<CompanionSettings>(json, JsonOptions);
            CompanionSettings settings = parsed ?? CompanionSettings.CreateDefault();

            ApplyLegacyMigrations(doc.RootElement, settings);
            Normalize(settings);
            return settings;
        }
        catch (JsonException)
        {
            return CompanionSettings.CreateDefault();
        }
    }

    public static CompanionSettings LoadFromFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return CompanionSettings.CreateDefault();
        }

        try
        {
            string json = File.ReadAllText(path);
            return Deserialize(json);
        }
        catch (IOException)
        {
            return CompanionSettings.CreateDefault();
        }
    }

    public static void SaveToFile(string path, CompanionSettings settings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(settings);

        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string json = Serialize(settings);
        string tempPath = path + ".tmp";
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, path, overwrite: true);
    }

    private static void ApplyLegacyMigrations(JsonElement root, CompanionSettings settings)
    {
        // Absorb legacy "stage1Physics" section and "gravity" / "gravityDipPerSec2" keys.
        if (TryGetPropertyIgnoreCase(root, "stage1Physics", out JsonElement legacyPhysics) &&
            legacyPhysics.ValueKind == JsonValueKind.Object)
        {
            if (TryGetDouble(legacyPhysics, "gravityPxPerSec2", out double gPx) && gPx > 0)
            {
                settings.Physics.GravityPxPerSec2 = gPx;
            }
            else if (TryGetDouble(legacyPhysics, "gravityDipPerSec2", out double gDip) && gDip > 0)
            {
                settings.Physics.GravityPxPerSec2 = gDip;
            }
            else if (TryGetDouble(legacyPhysics, "gravity", out double gLegacy) && gLegacy > 0)
            {
                settings.Physics.GravityPxPerSec2 = gLegacy;
            }

            if (TryGetDouble(legacyPhysics, "walkSpeedDip", out double walkDip) && walkDip > 0)
            {
                settings.Physics.WalkSpeedPxPerSec = walkDip;
            }
        }

        if (TryGetPropertyIgnoreCase(root, "physics", out JsonElement physicsEl) &&
            physicsEl.ValueKind == JsonValueKind.Object)
        {
            bool hasCurrentKey = TryGetPropertyIgnoreCase(physicsEl, "gravityPxPerSec2", out _);
            if (!hasCurrentKey)
            {
                if (TryGetDouble(physicsEl, "gravityDipPerSec2", out double gDip) && gDip > 0)
                {
                    settings.Physics.GravityPxPerSec2 = gDip;
                }
                else if (TryGetDouble(physicsEl, "gravity", out double gLegacy) && gLegacy > 0)
                {
                    settings.Physics.GravityPxPerSec2 = gLegacy;
                }
            }
        }

        // Bridge legacy weather keys onto additive Stage 2 fields if the new keys were omitted.
        if (TryGetPropertyIgnoreCase(root, "weather", out JsonElement weatherEl) &&
            weatherEl.ValueKind == JsonValueKind.Object)
        {
            if (!TryGetPropertyIgnoreCase(weatherEl, "particleDensity", out _) &&
                TryGetDouble(weatherEl, "rainDensity", out double legacyDensity))
            {
                settings.Weather.ParticleDensity = legacyDensity;
            }

            if (!TryGetPropertyIgnoreCase(weatherEl, "snowAccumulationEnabled", out _) &&
                TryGetBool(weatherEl, "snowAccumulation", out bool legacySnow))
            {
                settings.Weather.SnowAccumulationEnabled = legacySnow;
            }

            if (!TryGetPropertyIgnoreCase(weatherEl, "simMode", out _) &&
                TryGetString(weatherEl, "simulate", out string? legacySim) &&
                !string.IsNullOrWhiteSpace(legacySim) &&
                !string.Equals(legacySim.Trim(), "off", StringComparison.OrdinalIgnoreCase))
            {
                settings.Weather.SimMode = WeatherSimulator.ParseMode(legacySim, WeatherSimMode.Live).ToString();
            }

            bool hasAmbient = TryGetPropertyIgnoreCase(root, "ambient", out _);
            if (!hasAmbient)
            {
                if (TryGetDouble(weatherEl, "cpuHighThresholdPercent", out double cpuTh))
                {
                    settings.Ambient.CpuHighThreshold = cpuTh;
                }

                if (TryGetDouble(weatherEl, "memoryHighThresholdPercent", out double memTh))
                {
                    settings.Ambient.MemoryHighThreshold = memTh;
                }

                if (TryGetDouble(weatherEl, "batteryLowPercent", out double batLow))
                {
                    settings.Ambient.BatteryLowThreshold = (int)Math.Round(batLow);
                }

                if (TryGetDouble(weatherEl, "batteryCriticalPercent", out double batCrit))
                {
                    settings.Ambient.BatteryCriticalThreshold = (int)Math.Round(batCrit);
                }
            }
        }

        // Bridge legacy "vfx" or "stage3Vfx" keys onto additive Stage 3 fields if the new keys were omitted.
        JsonElement vfxEl = default;
        bool hasVfxEl =
            (TryGetPropertyIgnoreCase(root, "vfx", out vfxEl) && vfxEl.ValueKind == JsonValueKind.Object) ||
            (TryGetPropertyIgnoreCase(root, "stage3Vfx", out vfxEl) && vfxEl.ValueKind == JsonValueKind.Object);

        if (hasVfxEl)
        {
            if (!TryGetPropertyIgnoreCase(vfxEl, "enableKeyChordHook", out _) &&
                TryGetBool(vfxEl, "keyboardTriggersEnabled", out bool legacyKb))
            {
                settings.Vfx.EnableKeyChordHook = legacyKb;
            }

            if (!TryGetPropertyIgnoreCase(vfxEl, "enableAudioBeatVfx", out _) &&
                TryGetBool(vfxEl, "wasapiBeatEnabled", out bool legacyBeat))
            {
                settings.Vfx.EnableAudioBeatVfx = legacyBeat;
            }

            if (!TryGetPropertyIgnoreCase(vfxEl, "globalCooldownSeconds", out _) &&
                TryGetDouble(vfxEl, "globalCooldownSec", out double legacyCd))
            {
                settings.Vfx.GlobalCooldownSeconds = legacyCd;
            }
            else if (!TryGetPropertyIgnoreCase(vfxEl, "globalCooldownSec", out _) &&
                     TryGetDouble(vfxEl, "globalCooldownSeconds", out double currentCd))
            {
                settings.Vfx.GlobalCooldownSec = currentCd;
            }
        }

        // Upgrade legacy Stage 1/2 placeholder "false" entries in general.enabledModules when the
        // persisted JSON predates Stage 2 / Stage 3 schema fields, while preserving explicit user "false"
        // once Stage 2 / Stage 3 settings keys are present.
        if (settings.General?.EnabledModules is not null)
        {
            bool hasStage2Fields =
                TryGetPropertyIgnoreCase(root, "ambient", out _) ||
                (TryGetPropertyIgnoreCase(root, "weather", out JsonElement wEl) &&
                 wEl.ValueKind == JsonValueKind.Object &&
                 (TryGetPropertyIgnoreCase(wEl, "simMode", out _) ||
                  TryGetPropertyIgnoreCase(wEl, "particleDensity", out _) ||
                  TryGetPropertyIgnoreCase(wEl, "snowAccumulationEnabled", out _)));

            if (!hasStage2Fields)
            {
                if (TryGetModuleFlagIgnoreCase(settings.General.EnabledModules, "stage2Weather", out bool s2w) && !s2w)
                {
                    SetModuleFlagIgnoreCase(settings.General.EnabledModules, "stage2Weather", true);
                }

                if (TryGetModuleFlagIgnoreCase(settings.General.EnabledModules, "stage2Ambient", out bool s2a) && !s2a)
                {
                    SetModuleFlagIgnoreCase(settings.General.EnabledModules, "stage2Ambient", true);
                }
            }

            bool hasStage3Fields =
                hasVfxEl &&
                (TryGetPropertyIgnoreCase(vfxEl, "enabled", out _) ||
                 TryGetPropertyIgnoreCase(vfxEl, "enableKeyChordHook", out _) ||
                 TryGetPropertyIgnoreCase(vfxEl, "preset1Effect", out _));

            if (!hasStage3Fields &&
                TryGetModuleFlagIgnoreCase(settings.General.EnabledModules, "stage3Vfx", out bool s3) &&
                !s3)
            {
                SetModuleFlagIgnoreCase(settings.General.EnabledModules, "stage3Vfx", true);
            }

            JsonElement presenterEl = default;
            bool hasStage5Fields =
                TryGetPropertyIgnoreCase(root, "presenter", out presenterEl) &&
                presenterEl.ValueKind == JsonValueKind.Object &&
                (TryGetPropertyIgnoreCase(presenterEl, "enableComPptExtraction", out _) ||
                 TryGetPropertyIgnoreCase(presenterEl, "ttsRate", out _) ||
                 TryGetPropertyIgnoreCase(presenterEl, "autoBriefOnAppSwitch", out _));

            if (!hasStage5Fields &&
                TryGetModuleFlagIgnoreCase(settings.General.EnabledModules, "stage5AppPresenter", out bool s5) &&
                !s5)
            {
                SetModuleFlagIgnoreCase(settings.General.EnabledModules, "stage5AppPresenter", true);
                settings.Presenter.Enabled = true;
            }
        }
    }

    private static bool TryGetModuleFlagIgnoreCase(Dictionary<string, bool> modules, string key, out bool value)
    {
        foreach (KeyValuePair<string, bool> kv in modules)
        {
            if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                value = kv.Value;
                return true;
            }
        }

        value = false;
        return false;
    }

    private static void SetModuleFlagIgnoreCase(Dictionary<string, bool> modules, string key, bool value)
    {
        string? existingKey = null;
        foreach (string k in modules.Keys)
        {
            if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase))
            {
                existingKey = k;
                break;
            }
        }

        modules[existingKey ?? key] = value;
    }

    private static void Normalize(CompanionSettings settings)
    {
        // Unknown (<= 0 or future > CurrentSchemaVersion) versions safely normalize to current schema.
        settings.SchemaVersion = CurrentSchemaVersion;

        settings.General ??= new GeneralSettings();
        settings.Physics ??= new PhysicsSettings();
        settings.Weather ??= new WeatherSettings();
        settings.Ambient ??= new AmbientSettings();
        settings.Vfx ??= new VfxSettings();
        settings.Ai ??= new AiSettings();
        settings.Presenter ??= new PresenterSettings();
        settings.Hotkeys ??= new HotkeySettings();

        if (string.IsNullOrWhiteSpace(settings.General.DefaultSkinId))
        {
            settings.General.DefaultSkinId = CompanionSettings.DefaultCharacterSkinId;
        }

        settings.General.Suppression ??= new SuppressionSettings();
        settings.General.Suppression.GameProcesses ??= new List<string> { "valorant", "cs2", "leagueoflegends" };

        // Ensure all known module keys exist while preserving explicit user overrides.
        Dictionary<string, bool> defaultModules = GeneralSettings.CreateDefaultEnabledModules();
        if (settings.General.EnabledModules is null)
        {
            settings.General.EnabledModules = defaultModules;
        }
        else
        {
            var normalizedModules = new Dictionary<string, bool>(settings.General.EnabledModules, StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, bool> kv in defaultModules)
            {
                if (!normalizedModules.ContainsKey(kv.Key))
                {
                    normalizedModules[kv.Key] = kv.Value;
                }
            }

            settings.General.EnabledModules = normalizedModules;
        }

        if (settings.General.Characters is null || settings.General.Characters.Count == 0)
        {
            settings.General.Characters = new List<CharacterSlotSettings>
            {
                new()
                {
                    Id = "primary",
                    SkinId = settings.General.DefaultSkinId
                }
            };
        }
        else
        {
            for (int i = 0; i < settings.General.Characters.Count; i++)
            {
                CharacterSlotSettings slot = settings.General.Characters[i];
                if (string.IsNullOrWhiteSpace(slot.Id))
                {
                    slot.Id = i == 0 ? "primary" : $"c{i + 1}";
                }

                if (string.IsNullOrWhiteSpace(slot.SkinId))
                {
                    slot.SkinId = settings.General.DefaultSkinId;
                }
            }
        }

        settings.General.MasterVolume = Math.Clamp(settings.General.MasterVolume, 0.0, 1.0);
        if (string.IsNullOrWhiteSpace(settings.General.RenderQuality))
        {
            settings.General.RenderQuality = "auto";
        }

        // Physics sanity clamps.
        if (settings.Physics.GravityPxPerSec2 <= 0.0 || double.IsNaN(settings.Physics.GravityPxPerSec2))
        {
            settings.Physics.GravityPxPerSec2 = 1800.0;
        }

        if (settings.Physics.WalkSpeedPxPerSec <= 0.0 || double.IsNaN(settings.Physics.WalkSpeedPxPerSec))
        {
            settings.Physics.WalkSpeedPxPerSec = 110.0;
        }

        if (settings.Physics.RunSpeedPxPerSec <= 0.0 || double.IsNaN(settings.Physics.RunSpeedPxPerSec))
        {
            settings.Physics.RunSpeedPxPerSec = 240.0;
        }

        if (settings.Physics.MaxSpeedPxPerSec <= 0.0 || double.IsNaN(settings.Physics.MaxSpeedPxPerSec))
        {
            settings.Physics.MaxSpeedPxPerSec = 3500.0;
        }

        settings.Physics.MaxCharacters = Math.Clamp(settings.Physics.MaxCharacters, 1, 16);

        // Weather sanity clamps.
        if (string.IsNullOrWhiteSpace(settings.Weather.CityName))
        {
            settings.Weather.CityName = "Seoul";
        }

        settings.Weather.Latitude = double.IsFinite(settings.Weather.Latitude)
            ? Math.Clamp(settings.Weather.Latitude, -90.0, 90.0)
            : 37.5665;
        settings.Weather.Longitude = double.IsFinite(settings.Weather.Longitude)
            ? Math.Clamp(settings.Weather.Longitude, -180.0, 180.0)
            : 126.9780;
        settings.Weather.RefreshMinutes = Math.Clamp(settings.Weather.RefreshMinutes, 5, 120);
        settings.Weather.ParticleDensity = double.IsFinite(settings.Weather.ParticleDensity)
            ? Math.Clamp(settings.Weather.ParticleDensity, 0.25, 1.5)
            : 1.0;
        settings.Weather.RainDensity = double.IsFinite(settings.Weather.RainDensity)
            ? Math.Clamp(settings.Weather.RainDensity, 0.0, 2.0)
            : 1.0;
        settings.Weather.ParticleResolutionScale = double.IsFinite(settings.Weather.ParticleResolutionScale)
            ? Math.Clamp(settings.Weather.ParticleResolutionScale, 0.25, 1.0)
            : 0.5;
        settings.Weather.SimMode = WeatherSimulator.ParseMode(settings.Weather.SimMode, WeatherSimMode.Live).ToString();

        // Ambient sanity clamps.
        settings.Ambient.CpuHighThreshold = double.IsFinite(settings.Ambient.CpuHighThreshold)
            ? Math.Clamp(settings.Ambient.CpuHighThreshold, 30.0, 99.0)
            : 85.0;
        settings.Ambient.MemoryHighThreshold = double.IsFinite(settings.Ambient.MemoryHighThreshold)
            ? Math.Clamp(settings.Ambient.MemoryHighThreshold, 30.0, 99.0)
            : 85.0;
        settings.Ambient.BatteryLowThreshold = Math.Clamp(settings.Ambient.BatteryLowThreshold, 5, 60);
        settings.Ambient.BatteryCriticalThreshold = Math.Clamp(
            settings.Ambient.BatteryCriticalThreshold,
            2,
            Math.Min(30, settings.Ambient.BatteryLowThreshold));
        settings.Ambient.AlertCooldownSeconds = double.IsFinite(settings.Ambient.AlertCooldownSeconds)
            ? Math.Clamp(settings.Ambient.AlertCooldownSeconds, 5.0, 600.0)
            : 45.0;
        settings.Ambient.ReactionCooldownSeconds = double.IsFinite(settings.Ambient.ReactionCooldownSeconds)
            ? Math.Clamp(settings.Ambient.ReactionCooldownSeconds, 2.0, 300.0)
            : 20.0;

        // VFX sanity clamps.
        settings.Vfx.GlobalCooldownSec = double.IsFinite(settings.Vfx.GlobalCooldownSec)
            ? Math.Clamp(settings.Vfx.GlobalCooldownSec, 0.0, 30.0)
            : 1.2;
        settings.Vfx.GlobalCooldownSeconds = double.IsFinite(settings.Vfx.GlobalCooldownSeconds)
            ? Math.Clamp(settings.Vfx.GlobalCooldownSeconds, 0.0, 30.0)
            : 1.2;
        settings.Vfx.MaxConcurrentCinematic = Math.Clamp(settings.Vfx.MaxConcurrentCinematic, 1, 4);
        settings.Vfx.MaxConcurrentEffects = Math.Clamp(settings.Vfx.MaxConcurrentEffects, 1, 16);
        settings.Vfx.IntensityScale = double.IsFinite(settings.Vfx.IntensityScale)
            ? Math.Clamp(settings.Vfx.IntensityScale, 0.1, 2.0)
            : 1.0;
        settings.Vfx.BeatSensitivity = double.IsFinite(settings.Vfx.BeatSensitivity)
            ? Math.Clamp(settings.Vfx.BeatSensitivity, 1.05, 3.0)
            : 1.45;
        if (string.IsNullOrWhiteSpace(settings.Vfx.Preset1Effect))
        {
            settings.Vfx.Preset1Effect = "aot.thunder_spear";
        }
        if (string.IsNullOrWhiteSpace(settings.Vfx.Preset2Effect))
        {
            settings.Vfx.Preset2Effect = "dbz.kamehameha";
        }
        if (string.IsNullOrWhiteSpace(settings.Vfx.Preset3Effect))
        {
            settings.Vfx.Preset3Effect = "aot.levi_slash_combo";
        }

        // Stage 4 AI assistant: unknown providers fall back to "none"; numeric knobs are clamped.
        settings.Ai.Provider = DesktopCompanion.Core.Assistant.Llm.LlmProviderIds.Normalize(settings.Ai.Provider);
        settings.Ai.Model = (settings.Ai.Model ?? string.Empty).Trim();
        settings.Ai.Endpoint = (settings.Ai.Endpoint ?? string.Empty).Trim();
        settings.Ai.ResponseLanguage = string.IsNullOrWhiteSpace(settings.Ai.ResponseLanguage) ? "ko" : settings.Ai.ResponseLanguage.Trim();
        settings.Ai.BubbleAutoHideSeconds = Math.Clamp(settings.Ai.BubbleAutoHideSeconds, 0, 300);
        settings.Ai.MaxInputChars = Math.Clamp(settings.Ai.MaxInputChars, 500, 20000);
        settings.Ai.RequestTimeoutSeconds = Math.Clamp(settings.Ai.RequestTimeoutSeconds, 5, 180);

        // Presenter defaults & clamps.
        settings.Presenter.WatchedApps ??= new List<string> { "powerpnt", "code", "excel", "msedge", "chrome" };
        settings.Presenter.TtsRate = Math.Clamp(settings.Presenter.TtsRate, -5, 5);
        settings.Presenter.TtsVolume = Math.Clamp(settings.Presenter.TtsVolume, 0, 100);
        settings.Presenter.TtsDuckFactor = double.IsFinite(settings.Presenter.TtsDuckFactor)
            ? Math.Clamp(settings.Presenter.TtsDuckFactor, 0.05, 1.0)
            : 0.25;

        // Fill any missing/blank hotkey bindings with defaults.
        HotkeySettings defaults = new();
        HotkeySettings hk = settings.Hotkeys;
        if (string.IsNullOrWhiteSpace(hk.Quit)) hk.Quit = defaults.Quit;
        if (string.IsNullOrWhiteSpace(hk.Restart)) hk.Restart = defaults.Restart;
        if (string.IsNullOrWhiteSpace(hk.Pause)) hk.Pause = defaults.Pause;
        if (string.IsNullOrWhiteSpace(hk.MuteBgm)) hk.MuteBgm = defaults.MuteBgm;
        if (string.IsNullOrWhiteSpace(hk.GhostToggle)) hk.GhostToggle = defaults.GhostToggle;
        if (string.IsNullOrWhiteSpace(hk.SummonCharacters)) hk.SummonCharacters = defaults.SummonCharacters;
        if (string.IsNullOrWhiteSpace(hk.WeatherSimCycle)) hk.WeatherSimCycle = defaults.WeatherSimCycle;
        if (string.IsNullOrWhiteSpace(hk.VfxPreset1)) hk.VfxPreset1 = defaults.VfxPreset1;
        if (string.IsNullOrWhiteSpace(hk.VfxPreset2)) hk.VfxPreset2 = defaults.VfxPreset2;
        if (string.IsNullOrWhiteSpace(hk.VfxPreset3)) hk.VfxPreset3 = defaults.VfxPreset3;
        if (string.IsNullOrWhiteSpace(hk.AskClipboard)) hk.AskClipboard = defaults.AskClipboard;
        if (string.IsNullOrWhiteSpace(hk.ExplainActiveApp)) hk.ExplainActiveApp = defaults.ExplainActiveApp;
        if (string.IsNullOrWhiteSpace(hk.ToggleTts)) hk.ToggleTts = defaults.ToggleTts;
        if (string.IsNullOrWhiteSpace(hk.DismissBubble)) hk.DismissBubble = defaults.DismissBubble;
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        foreach (JsonProperty prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static bool TryGetDouble(JsonElement obj, string name, out double result)
    {
        if (TryGetPropertyIgnoreCase(obj, name, out JsonElement el) &&
            el.ValueKind == JsonValueKind.Number &&
            el.TryGetDouble(out result))
        {
            return true;
        }

        result = 0.0;
        return false;
    }

    private static bool TryGetBool(JsonElement obj, string name, out bool result)
    {
        if (TryGetPropertyIgnoreCase(obj, name, out JsonElement el))
        {
            if (el.ValueKind == JsonValueKind.True)
            {
                result = true;
                return true;
            }

            if (el.ValueKind == JsonValueKind.False)
            {
                result = false;
                return true;
            }
        }

        result = false;
        return false;
    }

    private static bool TryGetString(JsonElement obj, string name, out string? result)
    {
        if (TryGetPropertyIgnoreCase(obj, name, out JsonElement el) &&
            el.ValueKind == JsonValueKind.String)
        {
            result = el.GetString();
            return true;
        }

        result = null;
        return false;
    }
}
