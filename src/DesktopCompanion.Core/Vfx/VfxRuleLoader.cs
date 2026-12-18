using System.Text.Json;
using DesktopCompanion.Core.Contracts;

namespace DesktopCompanion.Core.Vfx;

/// <summary>
/// Parses <c>vfx_rules.default.json</c> and user-defined rule files into strongly-typed
/// <see cref="VfxRuleSet"/> records without throwing on malformed JSON.
/// </summary>
public static class VfxRuleLoader
{
    public const int CurrentSchemaVersion = 1;
    public const double DefaultGlobalCooldownSec = 1.2;
    public const int DefaultMaxConcurrentCinematic = 1;

    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    /// <summary>
    /// Loads a rule set from a JSON string. Falls back to <see cref="CreateBuiltInDefaults"/>
    /// with a diagnostic warning if the payload is null, empty, or malformed.
    /// </summary>
    public static VfxRuleSet LoadFromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return CreateBuiltInDefaults(new[] { "VFX rules JSON was empty; using built-in defaults." });
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(json, DocumentOptions);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return CreateBuiltInDefaults(new[] { "VFX rules root JSON must be an object; using built-in defaults." });
            }

            var warnings = new List<string>();
            int schemaVersion = TryGetInt(root, "schemaVersion", out int parsedVersion) && parsedVersion > 0
                ? parsedVersion
                : CurrentSchemaVersion;

            double globalCooldownSec = TryGetDouble(root, "globalCooldownSec", out double parsedGlobalCd) &&
                                       double.IsFinite(parsedGlobalCd)
                ? Math.Clamp(parsedGlobalCd, 0.0, 30.0)
                : DefaultGlobalCooldownSec;

            int maxConcurrentCinematic = TryGetInt(root, "maxConcurrentCinematic", out int parsedMaxCinematic)
                ? Math.Clamp(parsedMaxCinematic, 1, 8)
                : DefaultMaxConcurrentCinematic;

            if (!TryGetPropertyIgnoreCase(root, "rules", out JsonElement rulesEl) ||
                rulesEl.ValueKind != JsonValueKind.Array)
            {
                warnings.Add("VFX rules JSON is missing a 'rules' array; using built-in defaults.");
                return CreateBuiltInDefaults(warnings);
            }

            var rules = new List<VfxRuleDefinition>();
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int index = 0;

            foreach (JsonElement item in rulesEl.EnumerateArray())
            {
                index++;
                if (item.ValueKind != JsonValueKind.Object)
                {
                    warnings.Add($"Rule #{index} is not a JSON object and was skipped.");
                    continue;
                }

                if (!TryParseRule(item, index, warnings, out VfxRuleDefinition? rule) || rule is null)
                {
                    continue;
                }

                if (!seenIds.Add(rule.Id))
                {
                    warnings.Add($"Duplicate rule id '{rule.Id}' at rule #{index}; skipped.");
                    continue;
                }

                rules.Add(rule);
            }

            return new VfxRuleSet(
                SchemaVersion: schemaVersion,
                GlobalCooldownSec: globalCooldownSec,
                MaxConcurrentCinematic: maxConcurrentCinematic,
                Rules: rules,
                Warnings: warnings);
        }
        catch (JsonException ex)
        {
            return CreateBuiltInDefaults(new[] { $"Failed to parse VFX rules JSON ({ex.Message}); using built-in defaults." });
        }
    }

    /// <summary>
    /// Loads a rule set from disk if present, otherwise falls back to <paramref name="fallbackJson"/>
    /// or <see cref="CreateBuiltInDefaults"/>.
    /// </summary>
    public static VfxRuleSet LoadFromFile(string? path, string? fallbackJson = null)
    {
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
        {
            try
            {
                string text = File.ReadAllText(path);
                return LoadFromJson(text);
            }
            catch (IOException ex)
            {
                VfxRuleSet fallback = !string.IsNullOrWhiteSpace(fallbackJson)
                    ? LoadFromJson(fallbackJson)
                    : CreateBuiltInDefaults();

                var mergedWarnings = new List<string>(fallback.Warnings.Count + 1)
                {
                    $"Failed to read VFX rules file '{path}' ({ex.Message}); using fallback."
                };
                mergedWarnings.AddRange(fallback.Warnings);
                return fallback with { Warnings = mergedWarnings };
            }
        }

        return !string.IsNullOrWhiteSpace(fallbackJson)
            ? LoadFromJson(fallbackJson)
            : CreateBuiltInDefaults();
    }

    /// <summary>
    /// Returns the built-in 9 default Stage 3 VFX rules matching <c>Assets/vfx_rules.default.json</c>.
    /// </summary>
    public static VfxRuleSet CreateBuiltInDefaults(IEnumerable<string>? warnings = null)
    {
        KeyChordSpec.TryParse("Ctrl+S", out KeyChordSpec saveChord);
        KeyChordSpec.TryParse("Ctrl+Z", out KeyChordSpec undoChord);
        KeyChordSpec.TryParse("Ctrl+Alt+1", out KeyChordSpec hk1);
        KeyChordSpec.TryParse("Ctrl+Alt+2", out KeyChordSpec hk2);
        KeyChordSpec.TryParse("Ctrl+Alt+3", out KeyChordSpec hk3);

        var rules = new List<VfxRuleDefinition>
        {
            new(
                Id: "hotkey_thunder_spear",
                Enabled: true,
                When: new VfxTriggerCondition(VfxTriggerType.Hotkey, Keys: "Ctrl+Alt+1", ParsedChord: hk1, PresetSlot: 1),
                EffectId: "aot.thunder_spear",
                Anchor: VfxAnchorKind.Cursor,
                Priority: VfxPriority.Cinematic,
                SfxKey: "sfx_aot_spear.wav",
                CooldownSec: 1.5),
            new(
                Id: "hotkey_kamehameha",
                Enabled: true,
                When: new VfxTriggerCondition(VfxTriggerType.Hotkey, Keys: "Ctrl+Alt+2", ParsedChord: hk2, PresetSlot: 2),
                EffectId: "dbz.kamehameha",
                Anchor: VfxAnchorKind.Character,
                Priority: VfxPriority.Cinematic,
                SfxKey: "sfx_dbz_beam.wav",
                CooldownSec: 2.0),
            new(
                Id: "hotkey_levi_slash",
                Enabled: true,
                When: new VfxTriggerCondition(VfxTriggerType.Hotkey, Keys: "Ctrl+Alt+3", ParsedChord: hk3, PresetSlot: 3),
                EffectId: "aot.levi_slash_combo",
                Anchor: VfxAnchorKind.Character,
                Priority: VfxPriority.Cinematic,
                SfxKey: "sfx_aot_slash.wav",
                CooldownSec: 1.5),
            new(
                Id: "save_sparkle",
                Enabled: true,
                When: new VfxTriggerCondition(VfxTriggerType.KeyChord, Chord: "Ctrl+S", ParsedChord: saveChord, RepeatCount: 1, WithinSec: 0.0),
                EffectId: "core.save_sparkle",
                Anchor: VfxAnchorKind.ForegroundWindowTop,
                Priority: VfxPriority.Normal,
                SfxKey: "sfx_dbz_clash.wav",
                CooldownSec: 3.0),
            new(
                Id: "undo_spam_teleport",
                Enabled: true,
                When: new VfxTriggerCondition(VfxTriggerType.KeyChord, Chord: "Ctrl+Z", ParsedChord: undoChord, RepeatCount: 5, WithinSec: 2.0),
                EffectId: "dbz.instant_transmission",
                Anchor: VfxAnchorKind.Character,
                Priority: VfxPriority.Normal,
                SfxKey: "sfx_dbz_teleport.wav",
                CooldownSec: 5.0),
            new(
                Id: "cpu_high_aura",
                Enabled: true,
                When: new VfxTriggerCondition(VfxTriggerType.SystemAlert, Alert: SystemAlert.CpuHigh),
                EffectId: "dbz.ki_aura",
                Anchor: VfxAnchorKind.Character,
                Priority: VfxPriority.Ambient,
                SfxKey: "sfx_dbz_aura.wav",
                CooldownSec: 600.0),
            new(
                Id: "ac_connected_lightning",
                Enabled: true,
                When: new VfxTriggerCondition(VfxTriggerType.SystemAlert, Alert: SystemAlert.AcConnected),
                EffectId: "aot.transform_lightning",
                Anchor: VfxAnchorKind.Character,
                Priority: VfxPriority.Normal,
                SfxKey: "sfx_aot_transform.wav",
                CooldownSec: 30.0),
            new(
                Id: "window_close_steam",
                Enabled: true,
                When: new VfxTriggerCondition(VfxTriggerType.WindowEvent, WindowEvent: WindowTriggerEventKind.Destroyed, MinAreaPx: 200000.0),
                EffectId: "aot.steam_burst",
                Anchor: VfxAnchorKind.Window,
                Priority: VfxPriority.Ambient,
                SfxKey: "sfx_aot_gas.wav",
                CooldownSec: 20.0),
            new(
                Id: "audio_beat_shockwave",
                Enabled: false,
                When: new VfxTriggerCondition(VfxTriggerType.AudioBeat, MinStrength: 0.6),
                EffectId: "core.shockwave",
                Anchor: VfxAnchorKind.Character,
                Priority: VfxPriority.Ambient,
                SfxKey: null,
                CooldownSec: 0.4)
        };

        return new VfxRuleSet(
            SchemaVersion: CurrentSchemaVersion,
            GlobalCooldownSec: DefaultGlobalCooldownSec,
            MaxConcurrentCinematic: DefaultMaxConcurrentCinematic,
            Rules: rules,
            Warnings: warnings is null ? Array.Empty<string>() : new List<string>(warnings));
    }

    private static bool TryParseRule(
        JsonElement obj,
        int index,
        List<string> warnings,
        out VfxRuleDefinition? rule)
    {
        rule = null;

        if (!TryGetString(obj, "id", out string? id) || string.IsNullOrWhiteSpace(id))
        {
            warnings.Add($"Rule #{index} is missing 'id'; skipped.");
            return false;
        }

        if (!TryGetString(obj, "effect", out string? effectId) || string.IsNullOrWhiteSpace(effectId))
        {
            warnings.Add($"Rule '{id}' is missing 'effect'; skipped.");
            return false;
        }

        if (!TryGetPropertyIgnoreCase(obj, "when", out JsonElement whenEl) ||
            whenEl.ValueKind != JsonValueKind.Object)
        {
            warnings.Add($"Rule '{id}' is missing 'when' object; skipped.");
            return false;
        }

        if (!TryParseCondition(whenEl, id, warnings, out VfxTriggerCondition? condition) || condition is null)
        {
            return false;
        }

        bool enabled = !TryGetBool(obj, "enabled", out bool parsedEnabled) || parsedEnabled;
        VfxAnchorKind anchor = TryGetString(obj, "anchor", out string? anchorRaw)
            ? ParseAnchor(anchorRaw)
            : VfxAnchorKind.Character;

        VfxPresetDefinition? preset = VfxPresetCatalog.TryGet(effectId, out VfxPresetDefinition foundPreset)
            ? foundPreset
            : null;

        VfxPriority priority = TryGetString(obj, "priority", out string? prioRaw)
            ? ParsePriority(prioRaw, preset?.DefaultPriority ?? VfxPriority.Normal)
            : (preset?.DefaultPriority ?? VfxPriority.Normal);

        string? sfxKey = TryGetString(obj, "sfx", out string? parsedSfx) && !string.IsNullOrWhiteSpace(parsedSfx)
            ? parsedSfx.Trim()
            : null;

        double sfxVolumeScale = TryGetDouble(obj, "sfxVolumeScale", out double vol) && double.IsFinite(vol)
            ? Math.Clamp(vol, 0.0, 2.0)
            : (preset?.DefaultSfxVolumeScale ?? 1.0);

        double cooldownSec = TryGetDouble(obj, "cooldownSec", out double cd) && double.IsFinite(cd)
            ? Math.Clamp(cd, 0.0, 3600.0)
            : 0.0;

        string? replaceGroup = TryGetString(obj, "replaceGroup", out string? rg) && !string.IsNullOrWhiteSpace(rg)
            ? rg.Trim()
            : preset?.DefaultReplaceGroup;

        CharacterIntent? pose = TryGetString(obj, "characterPose", out string? poseRaw) &&
                                Enum.TryParse<CharacterIntent>(poseRaw, ignoreCase: true, out CharacterIntent parsedPose)
            ? parsedPose
            : preset?.DefaultCharacterPose;

        double poseDurationSec = TryGetDouble(obj, "poseDurationSec", out double poseDur) && double.IsFinite(poseDur)
            ? Math.Clamp(poseDur, 0.0, 10.0)
            : (preset?.DefaultPoseDurationSec ?? 0.0);

        double intensity = TryGetDouble(obj, "intensity", out double parsedIntensity) && double.IsFinite(parsedIntensity)
            ? Math.Clamp(parsedIntensity, 0.05, 1.0)
            : 1.0;

        rule = new VfxRuleDefinition(
            Id: id.Trim(),
            Enabled: enabled,
            When: condition,
            EffectId: effectId.Trim(),
            Anchor: anchor,
            Priority: priority,
            SfxKey: sfxKey,
            SfxVolumeScale: sfxVolumeScale,
            CooldownSec: cooldownSec,
            ReplaceGroup: replaceGroup,
            CharacterPose: pose,
            PoseDurationSec: poseDurationSec,
            Intensity: intensity);

        return true;
    }

    private static bool TryParseCondition(
        JsonElement whenEl,
        string ruleId,
        List<string> warnings,
        out VfxTriggerCondition? condition)
    {
        condition = null;

        if (!TryGetString(whenEl, "type", out string? typeRaw) || string.IsNullOrWhiteSpace(typeRaw))
        {
            warnings.Add($"Rule '{ruleId}' has missing 'when.type'; skipped.");
            return false;
        }

        VfxTriggerType triggerType = ParseTriggerType(typeRaw);
        switch (triggerType)
        {
            case VfxTriggerType.Hotkey:
            {
                TryGetString(whenEl, "keys", out string? keys);
                if (string.IsNullOrWhiteSpace(keys))
                {
                    TryGetString(whenEl, "chord", out keys);
                }

                int? presetSlot = TryGetInt(whenEl, "presetSlot", out int explicitSlot) && explicitSlot is >= 1 and <= 9
                    ? explicitSlot
                    : InferPresetSlot(keys);

                KeyChordSpec? parsedChord = null;
                if (!string.IsNullOrWhiteSpace(keys) && KeyChordSpec.TryParse(keys, out KeyChordSpec spec))
                {
                    parsedChord = spec;
                }

                if (string.IsNullOrWhiteSpace(keys) && !presetSlot.HasValue)
                {
                    warnings.Add($"Hotkey rule '{ruleId}' has neither 'keys' nor 'presetSlot'; skipped.");
                    return false;
                }

                condition = new VfxTriggerCondition(
                    Type: VfxTriggerType.Hotkey,
                    Keys: keys?.Trim(),
                    ParsedChord: parsedChord,
                    PresetSlot: presetSlot);
                return true;
            }

            case VfxTriggerType.KeyChord:
            {
                if (!TryGetString(whenEl, "chord", out string? chord) || string.IsNullOrWhiteSpace(chord))
                {
                    warnings.Add($"KeyChord rule '{ruleId}' is missing 'when.chord'; skipped.");
                    return false;
                }

                if (!KeyChordSpec.TryParse(chord, out KeyChordSpec parsedChord, requireCtrlOrAlt: true))
                {
                    warnings.Add($"KeyChord rule '{ruleId}' has unsafe or invalid chord '{chord}'; skipped.");
                    return false;
                }

                int repeatCount = TryGetInt(whenEl, "count", out int parsedCount)
                    ? Math.Clamp(parsedCount, 1, 20)
                    : (TryGetInt(whenEl, "repeatCount", out int parsedRepeat) ? Math.Clamp(parsedRepeat, 1, 20) : 1);

                double withinSec = TryGetDouble(whenEl, "withinSec", out double parsedWithin) && double.IsFinite(parsedWithin)
                    ? Math.Clamp(parsedWithin, 0.0, 30.0)
                    : (repeatCount > 1 ? 2.5 : 0.0);

                condition = new VfxTriggerCondition(
                    Type: VfxTriggerType.KeyChord,
                    Chord: chord.Trim(),
                    ParsedChord: parsedChord,
                    RepeatCount: repeatCount,
                    WithinSec: withinSec);
                return true;
            }

            case VfxTriggerType.SystemAlert:
            {
                if (!TryGetString(whenEl, "alert", out string? alertRaw) ||
                    string.IsNullOrWhiteSpace(alertRaw) ||
                    !Enum.TryParse<SystemAlert>(alertRaw.Trim(), ignoreCase: true, out SystemAlert alert))
                {
                    warnings.Add($"System rule '{ruleId}' has invalid 'when.alert'; skipped.");
                    return false;
                }

                condition = new VfxTriggerCondition(
                    Type: VfxTriggerType.SystemAlert,
                    Alert: alert);
                return true;
            }

            case VfxTriggerType.WindowEvent:
            {
                if (!TryGetString(whenEl, "event", out string? eventRaw) || string.IsNullOrWhiteSpace(eventRaw))
                {
                    warnings.Add($"Window rule '{ruleId}' is missing 'when.event'; skipped.");
                    return false;
                }

                WindowTriggerEventKind kind = ParseWindowEvent(eventRaw);
                if (kind == WindowTriggerEventKind.Unknown)
                {
                    warnings.Add($"Window rule '{ruleId}' has unknown 'when.event' '{eventRaw}'; skipped.");
                    return false;
                }

                double minAreaPx = TryGetDouble(whenEl, "minAreaPx", out double parsedArea) && double.IsFinite(parsedArea)
                    ? Math.Max(0.0, parsedArea)
                    : 0.0;

                condition = new VfxTriggerCondition(
                    Type: VfxTriggerType.WindowEvent,
                    WindowEvent: kind,
                    MinAreaPx: minAreaPx);
                return true;
            }

            case VfxTriggerType.AudioBeat:
            {
                double minStrength = TryGetDouble(whenEl, "minStrength", out double parsedStrength) && double.IsFinite(parsedStrength)
                    ? Math.Clamp(parsedStrength, 0.0, 1.0)
                    : 0.5;

                condition = new VfxTriggerCondition(
                    Type: VfxTriggerType.AudioBeat,
                    MinStrength: minStrength);
                return true;
            }

            default:
                warnings.Add($"Rule '{ruleId}' has unsupported trigger type '{typeRaw}'; skipped.");
                return false;
        }
    }

    private static int? InferPresetSlot(string? keys)
    {
        if (string.IsNullOrWhiteSpace(keys))
        {
            return null;
        }

        string trimmed = keys.Trim();
        if (trimmed.EndsWith("+1", StringComparison.Ordinal)) return 1;
        if (trimmed.EndsWith("+2", StringComparison.Ordinal)) return 2;
        if (trimmed.EndsWith("+3", StringComparison.Ordinal)) return 3;
        return null;
    }

    private static VfxTriggerType ParseTriggerType(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "hotkey" or "preset" => VfxTriggerType.Hotkey,
        "keychord" or "chord" => VfxTriggerType.KeyChord,
        "system" or "systemalert" => VfxTriggerType.SystemAlert,
        "window" or "windowevent" => VfxTriggerType.WindowEvent,
        "beat" or "audiobeat" => VfxTriggerType.AudioBeat,
        _ => VfxTriggerType.Unknown
    };

    private static VfxAnchorKind ParseAnchor(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "character" => VfxAnchorKind.Character,
        "cursor" => VfxAnchorKind.Cursor,
        "foregroundwindowtop" => VfxAnchorKind.ForegroundWindowTop,
        "window" => VfxAnchorKind.Window,
        "screencenter" => VfxAnchorKind.ScreenCenter,
        _ => VfxAnchorKind.Character
    };

    private static VfxPriority ParsePriority(string? raw, VfxPriority fallback) => raw?.Trim().ToLowerInvariant() switch
    {
        "ambient" => VfxPriority.Ambient,
        "normal" => VfxPriority.Normal,
        "cinematic" => VfxPriority.Cinematic,
        "critical" => VfxPriority.Critical,
        _ => fallback
    };

    private static WindowTriggerEventKind ParseWindowEvent(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "destroyed" or "closed" or "close" => WindowTriggerEventKind.Destroyed,
        "created" or "open" => WindowTriggerEventKind.Created,
        "foregroundchanged" or "foreground" => WindowTriggerEventKind.ForegroundChanged,
        "minimized" => WindowTriggerEventKind.Minimized,
        _ => WindowTriggerEventKind.Unknown
    };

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

    private static bool TryGetInt(JsonElement obj, string name, out int result)
    {
        if (TryGetPropertyIgnoreCase(obj, name, out JsonElement el) &&
            el.ValueKind == JsonValueKind.Number &&
            el.TryGetInt32(out result))
        {
            return true;
        }

        result = 0;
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
