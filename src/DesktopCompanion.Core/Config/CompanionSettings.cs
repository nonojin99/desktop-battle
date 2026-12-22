namespace DesktopCompanion.Core.Config;

/// <summary>
/// Root persisted settings model for DesktopCompanion (SchemaVersion = 1).
/// </summary>
public sealed class CompanionSettings
{
    public const int CurrentSchemaVersion = 1;
    public const string DefaultCharacterSkinId = "dbz_goku_ssj";

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    public GeneralSettings General { get; set; } = new();

    public PhysicsSettings Physics { get; set; } = new();

    public WeatherSettings Weather { get; set; } = new();

    public AmbientSettings Ambient { get; set; } = new();

    public VfxSettings Vfx { get; set; } = new();

    public AiSettings Ai { get; set; } = new();

    public PresenterSettings Presenter { get; set; } = new();

    public HotkeySettings Hotkeys { get; set; } = new();

    public static CompanionSettings CreateDefault() => new();
}

/// <summary>
/// General application settings, module toggles, suppression rules, and default character skin.
/// </summary>
public sealed class GeneralSettings
{
    public string DefaultSkinId { get; set; } = CompanionSettings.DefaultCharacterSkinId;

    public Dictionary<string, bool> EnabledModules { get; set; } = CreateDefaultEnabledModules();

    public string RenderQuality { get; set; } = "auto";

    public bool ReduceFlashing { get; set; } = true;

    public bool StartWithWindows { get; set; } = false;

    public bool BgmMuted { get; set; } = false;

    public double MasterVolume { get; set; } = 0.8;

    public SuppressionSettings Suppression { get; set; } = new();

    public List<CharacterSlotSettings> Characters { get; set; } = new()
    {
        new CharacterSlotSettings
        {
            Id = "primary",
            SkinId = CompanionSettings.DefaultCharacterSkinId
        }
    };

    public static Dictionary<string, bool> CreateDefaultEnabledModules() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["stage1Physics"] = true,
        ["stage2Weather"] = true,
        ["stage2Ambient"] = true,
        ["stage2WeatherAmbient"] = false,
        ["stage3Vfx"] = true,
        ["stage4ClipboardAssistant"] = false,
        ["stage5AppPresenter"] = true
    };
}

/// <summary>
/// Configured character slot persisted across sessions.
/// </summary>
public sealed class CharacterSlotSettings
{
    public string Id { get; set; } = "primary";

    public string SkinId { get; set; } = CompanionSettings.DefaultCharacterSkinId;
}

/// <summary>
/// Fullscreen, game, and presentation suppression rules.
/// </summary>
public sealed class SuppressionSettings
{
    public bool HideOnFullscreen { get; set; } = true;

    public bool DormantOnExclusiveFullscreen { get; set; } = true;

    public List<string> GameProcesses { get; set; } = new()
    {
        "valorant",
        "cs2",
        "leagueoflegends"
    };

    public string PresentationMode { get; set; } = "ghost";
}

/// <summary>
/// Stage 1 window-perching Shimeji physics settings.
/// </summary>
public sealed class PhysicsSettings
{
    public bool AllowDragThrow { get; set; } = true;

    public bool PerchOnOpenWindows { get; set; } = true;

    public double GravityPxPerSec2 { get; set; } = 1800.0;

    public double WalkSpeedPxPerSec { get; set; } = 110.0;

    public double RunSpeedPxPerSec { get; set; } = 240.0;

    public double MaxSpeedPxPerSec { get; set; } = 3500.0;

    public bool ShyMode { get; set; } = true;

    public bool AvoidCaptionButtons { get; set; } = true;

    public bool ZOrderAttach { get; set; } = false;

    public int MaxCharacters { get; set; } = 3;
}

/// <summary>
/// Stage 2 weather simulation and system telemetry reaction settings.
/// </summary>
public sealed class WeatherSettings
{
    public bool Enabled { get; set; } = true;

    public string LocationMode { get; set; } = "city";

    public string CityName { get; set; } = "Seoul";

    public double Latitude { get; set; } = 37.5665;

    public double Longitude { get; set; } = 126.9780;

    public int RefreshMinutes { get; set; } = 15;

    public string SimMode { get; set; } = "Live";

    public double ParticleDensity { get; set; } = 1.0;

    public bool SnowAccumulationEnabled { get; set; } = true;

    public string Simulate { get; set; } = "off";

    public double RainDensity { get; set; } = 1.0;

    public bool SnowAccumulation { get; set; } = true;

    public double ParticleResolutionScale { get; set; } = 0.5;

    public bool Lightning { get; set; } = true;

    public double CpuHighThresholdPercent { get; set; } = 85.0;

    public double MemoryHighThresholdPercent { get; set; } = 90.0;

    public int BatteryLowPercent { get; set; } = 20;

    public int BatteryCriticalPercent { get; set; } = 10;
}

/// <summary>
/// Stage 2 system telemetry alert thresholds, ambient companion reactions, and HUD badge settings.
/// </summary>
public sealed class AmbientSettings
{
    public bool Enabled { get; set; } = true;

    public double CpuHighThreshold { get; set; } = 85.0;

    public double MemoryHighThreshold { get; set; } = 85.0;

    public int BatteryLowThreshold { get; set; } = 20;

    public int BatteryCriticalThreshold { get; set; } = 10;

    public bool ShowSystemHudBadge { get; set; } = true;

    public double AlertCooldownSeconds { get; set; } = 45.0;

    public double ReactionCooldownSeconds { get; set; } = 20.0;
}

/// <summary>
/// Stage 3 trigger-driven cinematic VFX settings.
/// </summary>
public sealed class VfxSettings
{
    public bool Enabled { get; set; } = true;

    public bool EnableKeyChordHook { get; set; } = true;

    public bool EnableWindowCloseVfx { get; set; } = true;

    public bool EnableSystemAlertVfx { get; set; } = true;

    public bool EnableAudioBeatVfx { get; set; } = false;

    public double GlobalCooldownSeconds { get; set; } = 1.2;

    public int MaxConcurrentEffects { get; set; } = 4;

    public double IntensityScale { get; set; } = 1.0;

    public bool ReduceFlashing { get; set; } = false;

    public double BeatSensitivity { get; set; } = 1.45;

    public string Preset1Effect { get; set; } = "aot.thunder_spear";

    public string Preset2Effect { get; set; } = "dbz.kamehameha";

    public string Preset3Effect { get; set; } = "aot.levi_slash_combo";

    // Preserved M0/Stage 1-2 keys for 100% SchemaVersion=1 backward compatibility.
    public bool KeyboardTriggersEnabled { get; set; } = true;

    public bool IgnoreInjectedKeys { get; set; } = true;

    public bool WasapiBeatEnabled { get; set; } = false;

    public string? RulesPath { get; set; } = null;

    public double GlobalCooldownSec { get; set; } = 1.2;

    public int MaxConcurrentCinematic { get; set; } = 1;
}

/// <summary>
/// Stage 4 clipboard AI assistant settings.
/// </summary>
public sealed class AiSettings
{
    public string Provider { get; set; } = "none";

    public string Model { get; set; } = string.Empty;

    public string Endpoint { get; set; } = string.Empty;

    public bool AutoAnalyzeClipboard { get; set; } = false;

    public bool TtsEnabled { get; set; } = false;

    public int BubbleAutoHideSeconds { get; set; } = 15;

    public string ResponseLanguage { get; set; } = "ko";

    /// <summary>Clipboard text beyond this many characters is cut before it is sent.</summary>
    public int MaxInputChars { get; set; } = 4000;

    public int RequestTimeoutSeconds { get; set; } = 30;
}

/// <summary>
/// Stage 5 active application & PowerPoint presenter settings.
/// </summary>
public sealed class PresenterSettings
{
    public bool Enabled { get; set; } = true;

    public bool AutoBriefOnSlideChange { get; set; } = true;

    public bool AutoBriefOnAppSwitch { get; set; } = false;

    public bool EnableComPptExtraction { get; set; } = true;

    public bool EnableUiAutomationFallback { get; set; } = true;

    public bool ExcludeIncognitoTitles { get; set; } = true;

    public List<string> WatchedApps { get; set; } = new()
    {
        "powerpnt",
        "code",
        "excel",
        "msedge",
        "chrome"
    };

    public bool HighlightActiveWindow { get; set; } = true;

    public bool TtsEnabled { get; set; } = false;

    public int TtsRate { get; set; } = 1;

    public int TtsVolume { get; set; } = 85;

    public bool DuckBgmOnTts { get; set; } = true;

    public double TtsDuckFactor { get; set; } = 0.25;
}

/// <summary>
/// 14 non-colliding global hotkeys across Core and Stages 1–5.
/// </summary>
public sealed class HotkeySettings
{
    // Core & Stages 1–3 (10 hotkeys)
    public string Quit { get; set; } = "Ctrl+Alt+Q";
    public string Restart { get; set; } = "Ctrl+Alt+R";
    public string Pause { get; set; } = "Ctrl+Alt+P";
    public string MuteBgm { get; set; } = "Ctrl+Alt+M";
    public string GhostToggle { get; set; } = "Ctrl+Alt+H";
    public string SummonCharacters { get; set; } = "Ctrl+Alt+N";
    public string WeatherSimCycle { get; set; } = "Ctrl+Alt+W";
    public string VfxPreset1 { get; set; } = "Ctrl+Alt+1";
    public string VfxPreset2 { get; set; } = "Ctrl+Alt+2";
    public string VfxPreset3 { get; set; } = "Ctrl+Alt+3";

    // Stages 4–5 (4 hotkeys)
    public string AskClipboard { get; set; } = "Ctrl+Alt+A";
    public string ExplainActiveApp { get; set; } = "Ctrl+Alt+E";
    public string ToggleTts { get; set; } = "Ctrl+Alt+V";
    public string DismissBubble { get; set; } = "Ctrl+Alt+X";

    /// <summary>
    /// Returns all 14 global hotkey bindings keyed by action identifier.
    /// </summary>
    public IReadOnlyDictionary<string, string> ToDictionary() => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["quit"] = Quit,
        ["restart"] = Restart,
        ["pause"] = Pause,
        ["muteBgm"] = MuteBgm,
        ["ghostToggle"] = GhostToggle,
        ["summonCharacters"] = SummonCharacters,
        ["weatherSimCycle"] = WeatherSimCycle,
        ["vfxPreset1"] = VfxPreset1,
        ["vfxPreset2"] = VfxPreset2,
        ["vfxPreset3"] = VfxPreset3,
        ["askClipboard"] = AskClipboard,
        ["explainActiveApp"] = ExplainActiveApp,
        ["toggleTts"] = ToggleTts,
        ["dismissBubble"] = DismissBubble
    };
}
