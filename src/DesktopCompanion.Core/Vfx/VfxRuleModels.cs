using System.Collections.ObjectModel;
using DesktopCompanion.Core.Contracts;

namespace DesktopCompanion.Core.Vfx;

/// <summary>
/// Supported Stage 3 VFX trigger categories.
/// </summary>
public enum VfxTriggerType
{
    Unknown = 0,
    Hotkey = 1,
    KeyChord = 2,
    SystemAlert = 3,
    WindowEvent = 4,
    AudioBeat = 5
}

/// <summary>
/// Spatial anchor resolution mode for a triggered VFX event.
/// </summary>
public enum VfxAnchorKind
{
    Character = 0,
    Cursor = 1,
    ForegroundWindowTop = 2,
    Window = 3,
    ScreenCenter = 4
}

/// <summary>
/// Window lifecycle events eligible to trigger Stage 3 VFX rules.
/// </summary>
public enum WindowTriggerEventKind
{
    Unknown = 0,
    Destroyed = 1,
    Created = 2,
    ForegroundChanged = 3,
    Minimized = 4
}

/// <summary>
/// Well-known Win32 Virtual-Key constants relevant to safe chord matching and IME/Escape exclusion.
/// </summary>
public static class VirtualKeys
{
    public const int VkBackspace = 0x08;
    public const int VkTab = 0x09;
    public const int VkReturn = 0x0D;
    public const int VkShift = 0x10;
    public const int VkControl = 0x11;
    public const int VkMenu = 0x12;
    public const int VkHangul = 0x15;
    public const int VkHanja = 0x19;
    public const int VkEscape = 0x1B;
    public const int VkSpace = 0x20;
    public const int VkPrior = 0x21;
    public const int VkNext = 0x22;
    public const int VkEnd = 0x23;
    public const int VkHome = 0x24;
    public const int VkLeft = 0x25;
    public const int VkUp = 0x26;
    public const int VkRight = 0x27;
    public const int VkDown = 0x28;
    public const int VkInsert = 0x2D;
    public const int VkDelete = 0x2E;
    public const int VkLWin = 0x5B;
    public const int VkRWin = 0x5C;
    public const int VkF1 = 0x70;
    public const int VkF12 = 0x7B;
    public const int VkLShift = 0xA0;
    public const int VkRShift = 0xA1;
    public const int VkLControl = 0xA2;
    public const int VkRControl = 0xA3;
    public const int VkLMenu = 0xA4;
    public const int VkRMenu = 0xA5;
    public const int VkOemPlus = 0xBB;
    public const int VkOemComma = 0xBC;
    public const int VkOemMinus = 0xBD;
    public const int VkOemPeriod = 0xBE;
    public const int VkOem2 = 0xBF;
    public const int VkOem4 = 0xDB;
    public const int VkOem6 = 0xDD;
    public const int VkProcessKey = 0xE5;
    public const int VkPacket = 0xE7;

    /// <summary>
    /// Returns true if the virtual key is a modifier-only key or IME/composition/packet sentinel that must never trigger chords.
    /// </summary>
    public static bool IsIgnoredOrModifierOnly(int vk) => vk switch
    {
        <= 0 => true,
        VkShift or VkControl or VkMenu => true,
        VkLShift or VkRShift or VkLControl or VkRControl or VkLMenu or VkRMenu => true,
        VkLWin or VkRWin => true,
        VkHangul or VkHanja or VkProcessKey or VkPacket => true,
        _ => false
    };

    /// <summary>
    /// Returns true if the virtual key is Escape (0x1B), which is permanently hard-blocked to avoid PowerPoint / UI interference.
    /// </summary>
    public static bool IsEscape(int vk) => vk == VkEscape;
}

/// <summary>
/// Parsed key chord specification (e.g., Ctrl+S, Ctrl+Z, Ctrl+Alt+1).
/// Strictly rejects VK_ESCAPE (0x1B) and bare unmodified typing keys by default.
/// </summary>
public readonly record struct KeyChordSpec(
    int VirtualKey,
    bool Ctrl,
    bool Alt,
    bool Shift,
    string CanonicalName)
{
    public bool MatchesModifiers(bool ctrl, bool alt, bool shift) =>
        Ctrl == ctrl && Alt == alt && Shift == shift;

    /// <summary>
    /// Parses a human-readable chord string such as "Ctrl+S", "Ctrl+Z", or "Ctrl+Shift+K".
    /// Rejects Escape (0x1B) unconditionally and rejects chords without Ctrl or Alt unless <paramref name="requireCtrlOrAlt"/> is false.
    /// </summary>
    public static bool TryParse(string? gesture, out KeyChordSpec spec, bool requireCtrlOrAlt = true)
    {
        spec = default;
        if (string.IsNullOrWhiteSpace(gesture))
        {
            return false;
        }

        bool ctrl = false;
        bool alt = false;
        bool shift = false;
        int vk = 0;
        string? keyLabel = null;

        string[] parts = gesture.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return false;
        }

        foreach (string rawPart in parts)
        {
            string token = rawPart.Trim();
            if (token.Length == 0)
            {
                return false;
            }

            if (token.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Control", StringComparison.OrdinalIgnoreCase))
            {
                ctrl = true;
                continue;
            }

            if (token.Equals("Alt", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Menu", StringComparison.OrdinalIgnoreCase))
            {
                alt = true;
                continue;
            }

            if (token.Equals("Shift", StringComparison.OrdinalIgnoreCase))
            {
                shift = true;
                continue;
            }

            // Only one primary non-modifier key is allowed in a chord.
            if (vk != 0)
            {
                return false;
            }

            if (!TryParseKeyToken(token, out vk, out keyLabel))
            {
                return false;
            }
        }

        // Escape is strictly hard-blocked regardless of modifiers or configuration (#8 §3.1).
        if (vk == 0 || VirtualKeys.IsEscape(vk) || VirtualKeys.IsIgnoredOrModifierOnly(vk))
        {
            return false;
        }

        if (requireCtrlOrAlt && !ctrl && !alt)
        {
            return false;
        }

        string canonical = BuildCanonicalName(ctrl, alt, shift, keyLabel!);
        spec = new KeyChordSpec(vk, ctrl, alt, shift, canonical);
        return true;
    }

    private static string BuildCanonicalName(bool ctrl, bool alt, bool shift, string keyLabel)
    {
        var segments = new List<string>(4);
        if (ctrl) segments.Add("Ctrl");
        if (alt) segments.Add("Alt");
        if (shift) segments.Add("Shift");
        segments.Add(keyLabel);
        return string.Join('+', segments);
    }

    private static bool TryParseKeyToken(string token, out int vk, out string label)
    {
        vk = 0;
        label = string.Empty;

        if (token.Equals("Esc", StringComparison.OrdinalIgnoreCase) ||
            token.Equals("Escape", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (token.Length == 1)
        {
            char c = char.ToUpperInvariant(token[0]);
            if (c is >= 'A' and <= 'Z')
            {
                vk = c; // 0x41..0x5A
                label = c.ToString();
                return true;
            }

            if (c is >= '0' and <= '9')
            {
                vk = c; // 0x30..0x39
                label = c.ToString();
                return true;
            }
        }

        // Function keys F1..F12
        if ((token.Length == 2 || token.Length == 3) &&
            (token[0] == 'F' || token[0] == 'f') &&
            int.TryParse(token.AsSpan(1), out int fNum) &&
            fNum is >= 1 and <= 12)
        {
            vk = VirtualKeys.VkF1 + (fNum - 1);
            label = $"F{fNum}";
            return true;
        }

        switch (token.ToUpperInvariant())
        {
            case "SPACE":
                vk = VirtualKeys.VkSpace;
                label = "Space";
                return true;
            case "ENTER":
            case "RETURN":
                vk = VirtualKeys.VkReturn;
                label = "Enter";
                return true;
            case "TAB":
                vk = VirtualKeys.VkTab;
                label = "Tab";
                return true;
            case "BACK":
            case "BACKSPACE":
                vk = VirtualKeys.VkBackspace;
                label = "Backspace";
                return true;
            case "DEL":
            case "DELETE":
                vk = VirtualKeys.VkDelete;
                label = "Delete";
                return true;
            case "INS":
            case "INSERT":
                vk = VirtualKeys.VkInsert;
                label = "Insert";
                return true;
            case "HOME":
                vk = VirtualKeys.VkHome;
                label = "Home";
                return true;
            case "END":
                vk = VirtualKeys.VkEnd;
                label = "End";
                return true;
            case "PGUP":
            case "PAGEUP":
                vk = VirtualKeys.VkPrior;
                label = "PageUp";
                return true;
            case "PGDN":
            case "PAGEDOWN":
                vk = VirtualKeys.VkNext;
                label = "PageDown";
                return true;
            case "LEFT":
                vk = VirtualKeys.VkLeft;
                label = "Left";
                return true;
            case "UP":
                vk = VirtualKeys.VkUp;
                label = "Up";
                return true;
            case "RIGHT":
                vk = VirtualKeys.VkRight;
                label = "Right";
                return true;
            case "DOWN":
                vk = VirtualKeys.VkDown;
                label = "Down";
                return true;
            case "PLUS":
            case "OEMPLUS":
                vk = VirtualKeys.VkOemPlus;
                label = "Plus";
                return true;
            case "MINUS":
            case "OEMMINUS":
                vk = VirtualKeys.VkOemMinus;
                label = "Minus";
                return true;
            case "COMMA":
            case "OEMCOMMA":
                vk = VirtualKeys.VkOemComma;
                label = "Comma";
                return true;
            case "PERIOD":
            case "OEMPERIOD":
                vk = VirtualKeys.VkOemPeriod;
                label = "Period";
                return true;
            case "SLASH":
            case "OEM2":
                vk = VirtualKeys.VkOem2;
                label = "Slash";
                return true;
            case "OEM4":
            case "OEMOPENBRACKETS":
                vk = VirtualKeys.VkOem4;
                label = "Oem4";
                return true;
            case "OEM6":
            case "OEMCLOSEBRACKETS":
                vk = VirtualKeys.VkOem6;
                label = "Oem6";
                return true;
            default:
                return false;
        }
    }
}

/// <summary>
/// Strongly-typed trigger condition inside a <see cref="VfxRuleDefinition"/> ("when" block).
/// </summary>
public sealed record VfxTriggerCondition(
    VfxTriggerType Type,
    string? Keys = null,
    string? Chord = null,
    KeyChordSpec? ParsedChord = null,
    int RepeatCount = 1,
    double WithinSec = 0.0,
    SystemAlert? Alert = null,
    WindowTriggerEventKind WindowEvent = WindowTriggerEventKind.Unknown,
    double MinAreaPx = 0.0,
    double MinStrength = 0.0,
    int? PresetSlot = null);

/// <summary>
/// Strongly-typed Stage 3 VFX rule parsed from <c>vfx_rules.default.json</c> or user rules JSON.
/// </summary>
public sealed record VfxRuleDefinition(
    string Id,
    bool Enabled,
    VfxTriggerCondition When,
    string EffectId,
    VfxAnchorKind Anchor = VfxAnchorKind.Character,
    VfxPriority Priority = VfxPriority.Normal,
    string? SfxKey = null,
    double SfxVolumeScale = 1.0,
    double CooldownSec = 0.0,
    string? ReplaceGroup = null,
    CharacterIntent? CharacterPose = null,
    double PoseDurationSec = 0.0,
    double Intensity = 1.0);

/// <summary>
/// Root rule set loaded from <c>vfx_rules.default.json</c> or a user override file.
/// </summary>
public sealed record VfxRuleSet(
    int SchemaVersion,
    double GlobalCooldownSec,
    int MaxConcurrentCinematic,
    IReadOnlyList<VfxRuleDefinition> Rules,
    IReadOnlyList<string> Warnings)
{
    public bool HasWarnings => Warnings.Count > 0;
}

/// <summary>
/// Named cinematic VFX preset descriptor mapping logical effect IDs to rendering metadata,
/// SFX asset keys, optional sprite-sheet VFX asset key, and WCAG 2.3.1 safe flash intensity caps.
/// </summary>
public sealed record VfxPresetDefinition(
    string EffectId,
    string DisplayName,
    VfxKind Kind,
    uint AccentArgb,
    double DurationSec,
    VfxPriority DefaultPriority,
    IReadOnlyList<string> SfxKeys,
    string? SpriteAssetKey = null,
    double MaxFlashIntensity = VfxPresetCatalog.WcagMaxFlashIntensity,
    CharacterIntent? DefaultCharacterPose = null,
    double DefaultPoseDurationSec = 0.0,
    string? DefaultReplaceGroup = null,
    double DefaultSfxVolumeScale = 1.0)
{
    public string? PrimarySfxKey => SfxKeys.Count > 0 ? SfxKeys[0] : null;
}

/// <summary>
/// Registry of built-in Stage 3 cinematic &amp; reactive VFX presets supporting both
/// dotted canonical IDs (e.g. <c>"dbz.kamehameha"</c>, <c>"aot.thunder_spear"</c>)
/// and short logical aliases (e.g. <c>"kamehameha"</c>, <c>"ssj_transform"</c>, <c>"thunder_spear"</c>,
/// <c>"odm_slash"</c>, <c>"save_flash"</c>, <c>"undo_shatter"</c>, <c>"window_vanish"</c>,
/// <c>"beat_pulse"</c>, <c>"power_burst"</c>).
/// </summary>
public static class VfxPresetCatalog
{
    /// <summary>
    /// WCAG 2.3.1 photosensitive safety cap for flash/orb opacity when ReduceFlashing is active.
    /// </summary>
    public const double WcagMaxFlashIntensity = 0.35;

    private static readonly ReadOnlyCollection<VfxPresetDefinition> CanonicalPresets;
    private static readonly ReadOnlyDictionary<string, VfxPresetDefinition> Lookup;

    static VfxPresetCatalog()
    {
        var kamehameha = new VfxPresetDefinition(
            EffectId: "dbz.kamehameha",
            DisplayName: "Kamehameha Beam",
            Kind: VfxKind.Kamehameha,
            AccentArgb: 0xFF4FC3F7u,
            DurationSec: 1.8,
            DefaultPriority: VfxPriority.Cinematic,
            SfxKeys: new[] { "sfx_dbz_beam.wav", "sfx_dbz_charge.wav" },
            SpriteAssetKey: "dbz_vfx_explosion",
            MaxFlashIntensity: 0.32,
            DefaultCharacterPose: CharacterIntent.Beam,
            DefaultPoseDurationSec: 1.8,
            DefaultReplaceGroup: "cinematic.kamehameha",
            DefaultSfxVolumeScale: 1.0);

        var ssjTransform = new VfxPresetDefinition(
            EffectId: "dbz.ssj_transform",
            DisplayName: "Super Saiyan Transform",
            Kind: VfxKind.SsjTransform,
            AccentArgb: 0xFFFFD54Fu,
            DurationSec: 1.6,
            DefaultPriority: VfxPriority.Cinematic,
            SfxKeys: new[] { "sfx_dbz_aura.wav", "sfx_dbz_lightning.wav" },
            SpriteAssetKey: "dbz_vfx_clash_spark",
            MaxFlashIntensity: 0.30,
            DefaultCharacterPose: CharacterIntent.Charge,
            DefaultPoseDurationSec: 1.5,
            DefaultReplaceGroup: "cinematic.transform",
            DefaultSfxVolumeScale: 0.95);

        var thunderSpear = new VfxPresetDefinition(
            EffectId: "aot.thunder_spear",
            DisplayName: "Thunder Spear Strike",
            Kind: VfxKind.ThunderSpear,
            AccentArgb: 0xFFFF6E40u,
            DurationSec: 1.5,
            DefaultPriority: VfxPriority.Cinematic,
            SfxKeys: new[] { "sfx_aot_spear.wav", "sfx_aot_explosion.wav" },
            SpriteAssetKey: "aot_vfx_thunder_spear",
            MaxFlashIntensity: 0.35,
            DefaultCharacterPose: CharacterIntent.Attack,
            DefaultPoseDurationSec: 1.2,
            DefaultReplaceGroup: "cinematic.thunder_spear",
            DefaultSfxVolumeScale: 1.0);

        var odmSlash = new VfxPresetDefinition(
            EffectId: "aot.levi_slash_combo",
            DisplayName: "ODM Levi Slash Combo",
            Kind: VfxKind.OdmSlash,
            AccentArgb: 0xFF80DEEAu,
            DurationSec: 1.25,
            DefaultPriority: VfxPriority.Cinematic,
            SfxKeys: new[] { "sfx_aot_slash.wav", "sfx_aot_wire.wav" },
            SpriteAssetKey: "aot_vfx_slash",
            MaxFlashIntensity: 0.30,
            DefaultCharacterPose: CharacterIntent.Attack,
            DefaultPoseDurationSec: 1.1,
            DefaultReplaceGroup: "cinematic.odm_slash",
            DefaultSfxVolumeScale: 0.95);

        var saveFlash = new VfxPresetDefinition(
            EffectId: "core.save_sparkle",
            DisplayName: "Save Sparkle Flash",
            Kind: VfxKind.SaveFlash,
            AccentArgb: 0xFF81C784u,
            DurationSec: 0.65,
            DefaultPriority: VfxPriority.Normal,
            SfxKeys: new[] { "sfx_dbz_clash.wav" },
            SpriteAssetKey: "dbz_vfx_clash_spark",
            MaxFlashIntensity: 0.25,
            DefaultCharacterPose: CharacterIntent.Cheer,
            DefaultPoseDurationSec: 0.6,
            DefaultReplaceGroup: "keychord.save",
            DefaultSfxVolumeScale: 0.65);

        var undoShatter = new VfxPresetDefinition(
            EffectId: "dbz.instant_transmission",
            DisplayName: "Undo Shatter Teleport",
            Kind: VfxKind.UndoShatter,
            AccentArgb: 0xFFFFCA28u,
            DurationSec: 0.85,
            DefaultPriority: VfxPriority.Normal,
            SfxKeys: new[] { "sfx_dbz_teleport.wav" },
            SpriteAssetKey: "dbz_vfx_ghost",
            MaxFlashIntensity: 0.30,
            DefaultCharacterPose: CharacterIntent.Alert,
            DefaultPoseDurationSec: 0.8,
            DefaultReplaceGroup: "keychord.undo",
            DefaultSfxVolumeScale: 0.85);

        var kiAura = new VfxPresetDefinition(
            EffectId: "dbz.ki_aura",
            DisplayName: "Ki Overdrive Aura",
            Kind: VfxKind.Aura,
            AccentArgb: 0xFFFFAB00u,
            DurationSec: 2.0,
            DefaultPriority: VfxPriority.Ambient,
            SfxKeys: new[] { "sfx_dbz_aura.wav" },
            SpriteAssetKey: "dbz_vfx_clash_spark",
            MaxFlashIntensity: 0.25,
            DefaultCharacterPose: CharacterIntent.Charge,
            DefaultPoseDurationSec: 1.5,
            DefaultReplaceGroup: "system.cpu",
            DefaultSfxVolumeScale: 0.6);

        var transformLightning = new VfxPresetDefinition(
            EffectId: "aot.transform_lightning",
            DisplayName: "Titan Transform Lightning",
            Kind: VfxKind.Lightning,
            AccentArgb: 0xFFFFEA00u,
            DurationSec: 1.3,
            DefaultPriority: VfxPriority.Normal,
            SfxKeys: new[] { "sfx_aot_transform.wav" },
            SpriteAssetKey: "aot_vfx_spark",
            MaxFlashIntensity: 0.30,
            DefaultCharacterPose: CharacterIntent.Charge,
            DefaultPoseDurationSec: 1.2,
            DefaultReplaceGroup: "system.ac",
            DefaultSfxVolumeScale: 0.85);

        var windowVanish = new VfxPresetDefinition(
            EffectId: "aot.steam_burst",
            DisplayName: "Window Vanish Steam Burst",
            Kind: VfxKind.WindowVanish,
            AccentArgb: 0xFFCFD8DCu,
            DurationSec: 0.95,
            DefaultPriority: VfxPriority.Ambient,
            SfxKeys: new[] { "sfx_aot_gas.wav" },
            SpriteAssetKey: "aot_vfx_steam",
            MaxFlashIntensity: 0.20,
            DefaultCharacterPose: null,
            DefaultPoseDurationSec: 0.0,
            DefaultReplaceGroup: "window.vanish",
            DefaultSfxVolumeScale: 0.65);

        var beatPulse = new VfxPresetDefinition(
            EffectId: "core.shockwave",
            DisplayName: "Audio Beat Pulse",
            Kind: VfxKind.BeatPulse,
            AccentArgb: 0xFF64B5F6u,
            DurationSec: 0.45,
            DefaultPriority: VfxPriority.Ambient,
            SfxKeys: Array.Empty<string>(),
            SpriteAssetKey: "aot_vfx_spark",
            MaxFlashIntensity: 0.22,
            DefaultCharacterPose: null,
            DefaultPoseDurationSec: 0.0,
            DefaultReplaceGroup: "audio.beat",
            DefaultSfxVolumeScale: 0.5);

        var powerBurst = new VfxPresetDefinition(
            EffectId: "core.power_burst",
            DisplayName: "Power Burst",
            Kind: VfxKind.Aura,
            AccentArgb: 0xFFFFD740u,
            DurationSec: 1.35,
            DefaultPriority: VfxPriority.Cinematic,
            SfxKeys: new[] { "sfx_dbz_charge.wav", "sfx_dbz_explosion.wav" },
            SpriteAssetKey: "dbz_vfx_explosion",
            MaxFlashIntensity: 0.32,
            DefaultCharacterPose: CharacterIntent.Charge,
            DefaultPoseDurationSec: 1.2,
            DefaultReplaceGroup: "cinematic.power_burst",
            DefaultSfxVolumeScale: 0.9);

        var highlightPulse = new VfxPresetDefinition(
            EffectId: "core.highlight_pulse",
            DisplayName: "Window Highlight Pulse",
            Kind: VfxKind.HighlightPulse,
            AccentArgb: 0xFFFFD54Fu,
            DurationSec: 0.8,
            DefaultPriority: VfxPriority.Normal,
            SfxKeys: Array.Empty<string>(),
            SpriteAssetKey: null,
            MaxFlashIntensity: 0.28,
            DefaultCharacterPose: CharacterIntent.Point,
            DefaultPoseDurationSec: 0.8,
            DefaultReplaceGroup: "highlight",
            DefaultSfxVolumeScale: 0.0);

        var wcDeepBreath = new VfxPresetDefinition(
            EffectId: "wc.deep_breath",
            DisplayName: "Onyxia Deep Breath",
            Kind: VfxKind.DeepBreath,
            AccentArgb: 0xFFFF5722u,
            DurationSec: 2.0,
            DefaultPriority: VfxPriority.Cinematic,
            SfxKeys: new[] { "sfx_wc_fire_breath.wav", "sfx_wc_dragon_roar.wav" },
            SpriteAssetKey: "wc_vfx_fire_burst",
            MaxFlashIntensity: 0.32,
            DefaultCharacterPose: CharacterIntent.Beam,
            DefaultPoseDurationSec: 1.9,
            DefaultReplaceGroup: "cinematic.wc_deep_breath",
            DefaultSfxVolumeScale: 1.0);

        var wcCataclysm = new VfxPresetDefinition(
            EffectId: "wc.cataclysm",
            DisplayName: "Deathwing Cataclysm",
            Kind: VfxKind.Cataclysm,
            AccentArgb: 0xFFFF6D00u,
            DurationSec: 2.2,
            DefaultPriority: VfxPriority.Cinematic,
            SfxKeys: new[] { "sfx_wc_cataclysm.wav", "sfx_wc_dragon_roar.wav" },
            SpriteAssetKey: "wc_vfx_magma_crack",
            MaxFlashIntensity: 0.32,
            DefaultCharacterPose: CharacterIntent.Attack,
            DefaultPoseDurationSec: 2.0,
            DefaultReplaceGroup: "cinematic.wc_cataclysm",
            DefaultSfxVolumeScale: 1.0);

        var wcMetamorphosis = new VfxPresetDefinition(
            EffectId: "wc.metamorphosis",
            DisplayName: "Illidan Fel Slash Combo",
            Kind: VfxKind.FelSlash,
            AccentArgb: 0xFF39FF14u,
            DurationSec: 1.45,
            DefaultPriority: VfxPriority.Cinematic,
            SfxKeys: new[] { "sfx_wc_fel_slash.wav" },
            SpriteAssetKey: "wc_vfx_fel_slash",
            MaxFlashIntensity: 0.30,
            DefaultCharacterPose: CharacterIntent.Attack,
            DefaultPoseDurationSec: 1.3,
            DefaultReplaceGroup: "cinematic.wc_fel_slash",
            DefaultSfxVolumeScale: 0.95);

        var wcDarkArrows = new VfxPresetDefinition(
            EffectId: "wc.dark_arrows",
            DisplayName: "Sylvanas Dark Arrow Volley",
            Kind: VfxKind.DarkArrows,
            AccentArgb: 0xFFB388FFu,
            DurationSec: 1.65,
            DefaultPriority: VfxPriority.Cinematic,
            SfxKeys: new[] { "sfx_wc_dark_arrow.wav", "sfx_wc_banshee_wail.wav" },
            SpriteAssetKey: "wc_vfx_dark_volley",
            MaxFlashIntensity: 0.30,
            DefaultCharacterPose: CharacterIntent.Beam,
            DefaultPoseDurationSec: 1.5,
            DefaultReplaceGroup: "cinematic.wc_dark_arrows",
            DefaultSfxVolumeScale: 0.95);

        var list = new List<VfxPresetDefinition>
        {
            kamehameha,
            ssjTransform,
            thunderSpear,
            odmSlash,
            saveFlash,
            undoShatter,
            kiAura,
            transformLightning,
            windowVanish,
            beatPulse,
            powerBurst,
            highlightPulse,
            wcDeepBreath,
            wcCataclysm,
            wcMetamorphosis,
            wcDarkArrows
        };

        CanonicalPresets = new ReadOnlyCollection<VfxPresetDefinition>(list);

        var map = new Dictionary<string, VfxPresetDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (VfxPresetDefinition p in list)
        {
            map[p.EffectId] = p;
        }

        // Short logical aliases for convenient user/UI/settings references.
        map["kamehameha"] = kamehameha;
        map["beam"] = kamehameha;
        map["ssj_transform"] = ssjTransform;
        map["thunder_spear"] = thunderSpear;
        map["odm_slash"] = odmSlash;
        map["aot.odm_slash"] = odmSlash;
        map["levi_slash_combo"] = odmSlash;
        map["levi_slash"] = odmSlash;
        map["save_flash"] = saveFlash;
        map["save_sparkle"] = saveFlash;
        map["undo_shatter"] = undoShatter;
        map["instant_transmission"] = undoShatter;
        map["ki_aura"] = kiAura;
        map["aura"] = kiAura;
        map["transform_lightning"] = transformLightning;
        map["lightning"] = transformLightning;
        map["window_vanish"] = windowVanish;
        map["steam_burst"] = windowVanish;
        map["beat_pulse"] = beatPulse;
        map["shockwave"] = beatPulse;
        map["power_burst"] = powerBurst;
        map["dbz.power_burst"] = powerBurst;
        map["highlight_pulse"] = highlightPulse;
        map["deep_breath"] = wcDeepBreath;
        map["cataclysm"] = wcCataclysm;
        map["fel_slash"] = wcMetamorphosis;
        map["metamorphosis"] = wcMetamorphosis;
        map["dark_arrows"] = wcDarkArrows;

        Lookup = new ReadOnlyDictionary<string, VfxPresetDefinition>(map);
    }

    public static IReadOnlyList<VfxPresetDefinition> All => CanonicalPresets;

    public static bool TryGet(string? effectId, out VfxPresetDefinition preset)
    {
        if (!string.IsNullOrWhiteSpace(effectId) && Lookup.TryGetValue(effectId.Trim(), out VfxPresetDefinition? found))
        {
            preset = found;
            return true;
        }

        preset = null!;
        return false;
    }

    public static VfxPresetDefinition GetOrFallback(string? effectId)
    {
        if (TryGet(effectId, out VfxPresetDefinition preset))
        {
            return preset;
        }

        string normalizedId = string.IsNullOrWhiteSpace(effectId) ? "core.custom" : effectId.Trim();
        return new VfxPresetDefinition(
            EffectId: normalizedId,
            DisplayName: normalizedId,
            Kind: VfxKind.Custom,
            AccentArgb: 0xFFFFD54Fu,
            DurationSec: 0.8,
            DefaultPriority: VfxPriority.Normal,
            SfxKeys: Array.Empty<string>(),
            SpriteAssetKey: null,
            MaxFlashIntensity: WcagMaxFlashIntensity);
    }
}
