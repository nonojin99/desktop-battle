namespace DesktopCompanion.Core.Contracts;

/// <summary>
/// Built-in visual effect categories dispatched across the VFX bus.
/// </summary>
public enum VfxKind
{
    HighlightPulse,
    OdmWireAnchor,
    TeleportBurst,
    Shockwave,
    Beam,
    Spark,
    SteamBurst,
    Lightning,
    Aura,
    SaveSparkle,
    Custom,
    Kamehameha,
    SsjTransform,
    ThunderSpear,
    OdmSlash,
    SaveFlash,
    UndoShatter,
    WindowVanish,
    BeatPulse,
    DeepBreath,
    Cataclysm,
    FelSlash,
    DarkArrows
}

/// <summary>
/// Scheduling priority for VFX budget enforcement.
/// </summary>
public enum VfxPriority
{
    Ambient = 0,
    Normal = 1,
    Cinematic = 2,
    Critical = 3
}

/// <summary>
/// Platform-agnostic visual effect request in ScreenPx coordinates.
/// </summary>
public sealed record VfxEvent(
    VfxKind Kind,
    string Source,
    PxPoint OriginPx = default,
    PxPoint TargetPx = default,
    PxRect? TargetRectPx = null,
    uint AccentArgb = 0xFFFFD54Fu,
    double DurationSec = 0.6,
    string? ReplaceGroup = null,
    VfxPriority Priority = VfxPriority.Normal,
    double Intensity = 1.0,
    string? CustomEffectId = null)
{
    public static VfxEvent HighlightPulse(
        PxRect targetRectPx,
        string source = "stage5",
        uint accentArgb = 0xFFFFD54Fu,
        double durationSec = 0.8,
        string? replaceGroup = "highlight") =>
        new(
            VfxKind.HighlightPulse,
            source,
            OriginPx: targetRectPx.Center,
            TargetPx: targetRectPx.Center,
            TargetRectPx: targetRectPx,
            AccentArgb: accentArgb,
            DurationSec: durationSec,
            ReplaceGroup: replaceGroup,
            Priority: VfxPriority.Normal);

    public static VfxEvent OdmWireAnchor(
        PxPoint originPx,
        PxPoint targetPx,
        string source = "stage1",
        uint accentArgb = 0xFFE0F7FAu,
        double durationSec = 0.45,
        string? replaceGroup = null) =>
        new(
            VfxKind.OdmWireAnchor,
            source,
            OriginPx: originPx,
            TargetPx: targetPx,
            AccentArgb: accentArgb,
            DurationSec: durationSec,
            ReplaceGroup: replaceGroup,
            Priority: VfxPriority.Normal);

    public static VfxEvent TeleportBurst(
        PxPoint originPx,
        PxPoint targetPx = default,
        string source = "stage1",
        uint accentArgb = 0xFFFFD54Fu,
        double durationSec = 0.35,
        string? replaceGroup = null) =>
        new(
            VfxKind.TeleportBurst,
            source,
            OriginPx: originPx,
            TargetPx: targetPx == default ? originPx : targetPx,
            AccentArgb: accentArgb,
            DurationSec: durationSec,
            ReplaceGroup: replaceGroup,
            Priority: VfxPriority.Normal);

    public static VfxEvent Shockwave(
        PxPoint originPx,
        string source = "core",
        uint accentArgb = 0xFFFFB300u,
        double durationSec = 0.45,
        double intensity = 1.0,
        string? replaceGroup = null) =>
        new(
            VfxKind.Shockwave,
            source,
            OriginPx: originPx,
            TargetPx: originPx,
            AccentArgb: accentArgb,
            DurationSec: durationSec,
            ReplaceGroup: replaceGroup,
            Priority: VfxPriority.Normal,
            Intensity: intensity);

    public static VfxEvent Beam(
        PxPoint originPx,
        PxPoint targetPx,
        string source = "vfx",
        uint accentArgb = 0xFF4FC3F7u,
        double durationSec = 1.4,
        double intensity = 1.0,
        string? replaceGroup = null) =>
        new(
            VfxKind.Beam,
            source,
            OriginPx: originPx,
            TargetPx: targetPx,
            AccentArgb: accentArgb,
            DurationSec: durationSec,
            ReplaceGroup: replaceGroup,
            Priority: VfxPriority.Cinematic,
            Intensity: intensity);

    public static VfxEvent Spark(
        PxPoint originPx,
        string source = "core",
        uint accentArgb = 0xFFFFE082u,
        double durationSec = 0.3,
        string? replaceGroup = null) =>
        new(
            VfxKind.Spark,
            source,
            OriginPx: originPx,
            TargetPx: originPx,
            AccentArgb: accentArgb,
            DurationSec: durationSec,
            ReplaceGroup: replaceGroup,
            Priority: VfxPriority.Ambient);
}

/// <summary>
/// Shared event bus used by all modules to emit visual effects without direct coupling.
/// </summary>
public interface IVfxBus
{
    void Emit(VfxEvent vfxEvent);

    event Action<VfxEvent>? Emitted;
}
