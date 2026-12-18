namespace DesktopCompanion.Core.Contracts;

/// <summary>
/// Arbitration priority for exclusive character control leases.
/// Higher values preempt lower values.
/// </summary>
public enum BehaviorPriority
{
    Ambient = 0,
    IdleWander = 1,
    UserDrag = 2,
    WeatherReact = 3,
    AssistantSpeech = 4,
    PresenterBriefing = 5,
    Suppression = 6
}

/// <summary>
/// Locomotion style requested when directing a character to a destination.
/// </summary>
public enum MoveStyle
{
    Walk = 0,
    Jump = 1,
    OdmWireZip = 2,
    Teleport = 3
}

/// <summary>
/// Logical character animation intent mapped to skin-specific sprite animations via skins.json.
/// </summary>
public enum CharacterIntent
{
    Idle = 0,
    Walk = 1,
    Attack = 2,
    Jump = 3,
    Fall = 4,
    Hang = 5,
    Sit = 6,
    Charge = 7,
    Cheer = 8,
    Drag = 9,
    Talk = 10,
    Think = 11,
    Point = 12,
    Salute = 13,
    Alert = 14,
    Sleep = 15,
    Sweat = 16,
    Tired = 17,
    Beam = 18,
    Hit = 19
}

public static class CharacterIntentExtensions
{
    /// <summary>
    /// Converts a logical intent into the lowercase key used by skins.json intent maps.
    /// </summary>
    public static string ToAnimationKey(this CharacterIntent intent) => intent switch
    {
        CharacterIntent.Idle => "idle",
        CharacterIntent.Walk => "walk",
        CharacterIntent.Attack => "attack",
        CharacterIntent.Jump => "jump",
        CharacterIntent.Fall => "fall",
        CharacterIntent.Hang => "hang",
        CharacterIntent.Sit => "sit",
        CharacterIntent.Charge => "charge",
        CharacterIntent.Cheer => "cheer",
        CharacterIntent.Drag => "drag",
        CharacterIntent.Talk => "cheer",
        CharacterIntent.Think => "idle",
        CharacterIntent.Point => "attack",
        CharacterIntent.Salute => "cheer",
        CharacterIntent.Alert => "charge",
        CharacterIntent.Sleep => "sit",
        CharacterIntent.Sweat => "idle",
        CharacterIntent.Tired => "sit",
        CharacterIntent.Beam => "beam",
        CharacterIntent.Hit => "hit",
        _ => "idle"
    };
}

/// <summary>
/// Controls a single desktop companion character instance.
/// </summary>
public interface ICharacterController
{
    string Id { get; }

    string SkinId { get; }

    PxPoint PositionPx { get; }

    PxPoint SpeechAnchorPx { get; }

    bool FacingLeft { get; set; }

    nint AttachedHwnd { get; }

    event Action<PxPoint>? SpeechAnchorMoved;

    event Action? CharacterDoubleClicked;

    IDisposable? AcquireBehavior(string ownerId, BehaviorPriority priority, TimeSpan? ttl = null);

    Task MoveToAsync(
        PxPoint targetPx,
        MoveStyle style = MoveStyle.Walk,
        CharacterIntent arriveIntent = CharacterIntent.Idle,
        CancellationToken cancellationToken = default);

    void SetIntent(CharacterIntent intent);

    void SetSkin(string skinId);
}

/// <summary>
/// Manages the active set of companion characters on the desktop.
/// </summary>
public interface ICharacterManager
{
    IReadOnlyList<ICharacterController> Characters { get; }

    ICharacterController? Primary { get; }

    ICharacterController Spawn(string skinId, PxPoint positionPx);

    bool Remove(string characterId);

    event Action<ICharacterController>? CharacterAdded;

    event Action<ICharacterController>? CharacterRemoved;
}
