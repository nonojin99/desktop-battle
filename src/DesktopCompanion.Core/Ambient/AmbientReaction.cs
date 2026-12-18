using DesktopCompanion.Core.Contracts;

namespace DesktopCompanion.Core.Ambient;

/// <summary>
/// Categorized ambient companion reactions driven by system telemetry and live weather.
/// </summary>
public enum AmbientReactionKind
{
    None = 0,
    CpuOverheat = 1,
    MemoryHeavy = 2,
    LowBatteryTired = 3,
    PowerChargeBurst = 4,
    RainShelter = 5,
    SnowPlay = 6,
    ThunderStartle = 7
}

/// <summary>
/// Actionable recommendation emitted by <see cref="AmbientDirector"/> for the companion character,
/// VFX bus, audio service, and optional status toast/HUD.
/// </summary>
public sealed record AmbientReaction(
    AmbientReactionKind Kind,
    string Message,
    CharacterIntent SuggestedIntent,
    VfxEvent? SuggestedVfx,
    string? SfxKey,
    double DurationSec)
{
    public static AmbientReaction None { get; } = new(
        AmbientReactionKind.None,
        string.Empty,
        CharacterIntent.Idle,
        null,
        null,
        0.0);

    public bool HasReaction => Kind != AmbientReactionKind.None;
}
