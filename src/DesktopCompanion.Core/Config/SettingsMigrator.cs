using System.Text.Json;
using System.Text.Json.Serialization;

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
    }

    private static void Normalize(CompanionSettings settings)
    {
        // Unknown (<= 0 or future > CurrentSchemaVersion) versions safely normalize to current schema.
        settings.SchemaVersion = CurrentSchemaVersion;

        settings.General ??= new GeneralSettings();
        settings.Physics ??= new PhysicsSettings();
        settings.Weather ??= new WeatherSettings();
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
        settings.Weather.RefreshMinutes = Math.Clamp(settings.Weather.RefreshMinutes, 5, 120);
        settings.Weather.RainDensity = Math.Clamp(settings.Weather.RainDensity, 0.0, 2.0);
        settings.Weather.ParticleResolutionScale = Math.Clamp(settings.Weather.ParticleResolutionScale, 0.25, 1.0);

        // VFX sanity clamps.
        settings.Vfx.GlobalCooldownSec = Math.Clamp(settings.Vfx.GlobalCooldownSec, 0.0, 30.0);
        settings.Vfx.MaxConcurrentCinematic = Math.Clamp(settings.Vfx.MaxConcurrentCinematic, 1, 4);

        // Presenter defaults.
        settings.Presenter.WatchedApps ??= new List<string> { "powerpnt", "code", "excel", "msedge", "chrome" };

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
}
