using System.Windows.Media.Imaging;
using DesktopCompanion.Core.Ambient;
using DesktopCompanion.Core.Config;
using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Core.Physics;
using DesktopCompanion.Overlay;
using DesktopCompanion.Shell;

namespace DesktopCompanion.Modules.Physics;

/// <summary>
/// Stage 1 companion character controller wiring pure Core physics/brain (CharacterBody,
/// CharacterBrain, BehaviorArbiter, ShakeDetector, ThrowEstimator) to Option B layered windows
/// (CharacterWindow + click-through CharacterFxWindow), SkinLibrary, IVfxBus, and IAudioService.
/// </summary>
internal sealed class CharacterAgent : ICharacterController, IDisposable
{
    private const string AmbientReactionOwnerId = "stage2Ambient";
    private const string VfxPoseOwnerId = "stage3Vfx";
    private const string AssistantPoseOwnerId = "stage4ClipboardAssistant";

    private readonly SkinLibrary _skinLibrary;
    private readonly IWindowTracker _windowTracker;
    private readonly IVfxBus _vfxBus;
    private readonly IAudioService _audio;
    private readonly Func<double> _clockSec;

    private readonly CharacterBody _body;
    private readonly BehaviorArbiter _arbiter;
    private readonly ShakeDetector _shakeDetector;
    private readonly ThrowEstimator _throwEstimator;
    private readonly CharacterBrain _brain;
    private readonly CharacterWindow _window;
    private readonly CharacterFxWindow _fxWindow;

    private LoadedSkin _loadedSkin;
    private double _animTimeSec;
    private string _lastAnimName = string.Empty;
    private nint _watchedHwnd;
    private PxPoint _lastReportedSpeechAnchorPx;
    private bool _hasReportedSpeechAnchor;
    private bool _isHidden;
    private bool _ghostMode;
    private bool _disposed;

    private IDisposable? _ambientReactionLease;
    private IDisposable? _vfxPoseLease;
    private IDisposable? _assistantPoseLease;
    private TaskCompletionSource<bool>? _pendingMoveTcs;
    private CancellationTokenRegistration _pendingMoveCtr;
    private PxPoint _pendingMoveTargetPx;

    public string Id { get; }

    public string SkinId => _loadedSkin.Definition.Id;

    public string SkinDisplayName => _loadedSkin.Definition.DisplayName;

    public PxPoint PositionPx => _body.PositionPx;

    public PxPoint SpeechAnchorPx => ComputeSpeechAnchorPx(_body.MonitorScale);

    public bool FacingLeft
    {
        get => _body.FacingLeft;
        set => _body.FacingLeft = value;
    }

    public nint AttachedHwnd => _body.AttachedHwnd;

    public CharacterBrainState BrainState => _brain.State;

    public bool IsBeingDragged => _brain.State == CharacterBrainState.Dragged;

    public bool NeedsFullFramerate =>
        !_isHidden &&
        (_brain.State is not (CharacterBrainState.Idle or CharacterBrainState.Sit) ||
         _body.VelocityPxPerSec.LengthSquared > 4.0);

    public event Action<PxPoint>? SpeechAnchorMoved;
    public event Action? CharacterDoubleClicked;
    public event Action<CharacterAgent, string>? SkinChangedByUser;
    public event Action? GhostToggleRequested;
    public event Action? QuitRequested;

    public CharacterAgent(
        string id,
        string initialSkinId,
        PxPoint initialPositionPx,
        PhysicsSettings physicsSettings,
        SkinLibrary skinLibrary,
        IWindowTracker windowTracker,
        IVfxBus vfxBus,
        IAudioService audio,
        Func<double> clockSec)
    {
        Id = id;
        _skinLibrary = skinLibrary ?? throw new ArgumentNullException(nameof(skinLibrary));
        _windowTracker = windowTracker ?? throw new ArgumentNullException(nameof(windowTracker));
        _vfxBus = vfxBus ?? throw new ArgumentNullException(nameof(vfxBus));
        _audio = audio ?? throw new ArgumentNullException(nameof(audio));
        _clockSec = clockSec ?? throw new ArgumentNullException(nameof(clockSec));

        _loadedSkin = _skinLibrary.LoadSkin(initialSkinId);

        _body = new CharacterBody(initialPositionPx);
        _arbiter = new BehaviorArbiter(_clockSec);
        _shakeDetector = new ShakeDetector();
        _throwEstimator = new ThrowEstimator();
        _brain = new CharacterBrain(
            _body,
            _arbiter,
            _shakeDetector,
            _throwEstimator,
            prefersTeleport: _loadedSkin.Definition.PrefersTeleport);

        _window = new CharacterWindow(() => _skinLibrary.Skins);
        _fxWindow = new CharacterFxWindow();

        ApplyPhysicsSettings(physicsSettings);
        ApplySkinMetrics();

        _window.DragStarted += OnWindowDragStarted;
        _window.DragMoved += OnWindowDragMoved;
        _window.DragEnded += OnWindowDragEnded;
        _window.DoubleClicked += () => CharacterDoubleClicked?.Invoke();
        _window.SkinSelected += skinId =>
        {
            SetSkin(skinId);
            SkinChangedByUser?.Invoke(this, skinId);
        };
        _window.CelebrateRequested += TriggerCelebrate;
        _window.GhostToggleRequested += () => GhostToggleRequested?.Invoke();
        _window.QuitRequested += () => QuitRequested?.Invoke();

        _window.EnsureShown();
        RenderCurrentFrame(0.0, _clockSec(), forceTopmost: true);
    }

    public void ApplyPhysicsSettings(PhysicsSettings settings)
    {
        if (settings is null)
        {
            return;
        }

        _body.GravityPxPerSec2 = settings.GravityPxPerSec2;
        _body.MaxSpeedPxPerSec = settings.MaxSpeedPxPerSec;
        _brain.WalkSpeedPxPerSec = settings.WalkSpeedPxPerSec;
    }

    public IDisposable? AcquireBehavior(string ownerId, BehaviorPriority priority, TimeSpan? ttl = null) =>
        _arbiter.TryAcquire(ownerId, priority, ttl);

    public Task MoveToAsync(
        PxPoint targetPx,
        MoveStyle style = MoveStyle.Walk,
        CharacterIntent arriveIntent = CharacterIntent.Idle,
        CancellationToken cancellationToken = default)
    {
        CancelPendingMove();

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled(cancellationToken);
        }

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingMoveTcs = tcs;
        _pendingMoveTargetPx = targetPx;

        if (cancellationToken.CanBeCanceled)
        {
            _pendingMoveCtr = cancellationToken.Register(() =>
            {
                tcs.TrySetCanceled(cancellationToken);
            });
        }

        _brain.RequestMoveTo(targetPx, style, arriveIntent);
        return tcs.Task;
    }

    public void SetIntent(CharacterIntent intent)
    {
        _brain.SetExternalIntent(intent);
        if (intent is CharacterIntent.Cheer or CharacterIntent.Salute)
        {
            _brain.TriggerCelebrate(1.6);
        }
    }

    public void SetSkin(string skinId)
    {
        if (_disposed)
        {
            return;
        }

        LoadedSkin next = _skinLibrary.LoadSkin(skinId);
        if (string.Equals(next.Definition.Id, _loadedSkin.Definition.Id, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _loadedSkin = next;
        _lastAnimName = string.Empty;
        _animTimeSec = 0.0;
        ApplySkinMetrics();

        // Emit brief transformation burst on skin change.
        _vfxBus.Emit(VfxEvent.TeleportBurst(_body.PositionPx, _body.PositionPx, source: "stage1", accentArgb: _brain.AccentArgb, durationSec: 0.35));
        _audio.PlaySfx(IsDbzSkin ? "dbz_aura" : "aot_gas", 0.75);
    }

    public void SummonTo(PxPoint targetPx)
    {
        if (_disposed)
        {
            return;
        }

        MoveStyle style = _loadedSkin.Definition.PrefersTeleport ? MoveStyle.Teleport : MoveStyle.OdmWireZip;
        _brain.RequestMoveTo(targetPx, style, CharacterIntent.Cheer);
    }

    public void TriggerCelebrate()
    {
        if (_disposed)
        {
            return;
        }

        _brain.TriggerCelebrate(1.8);
        _vfxBus.Emit(VfxEvent.Shockwave(_body.PositionPx, source: "stage1", accentArgb: _brain.AccentArgb, durationSec: 0.45));
        _audio.PlaySfx(IsDbzSkin ? "dbz_aura" : "aot_gas", 0.85);
    }

    public void ShowReactionBadge(AmbientReactionKind kind, double durationSec)
    {
        if (_disposed || _isHidden || _ghostMode)
        {
            return;
        }

        _fxWindow.ShowReactionBadge(kind, durationSec, _clockSec());
        _window.PositionSynchronizedPx(
            _body.PositionPx,
            _loadedSkin.Definition.FootAnchorRatio,
            _body.MonitorScale,
            _fxWindow,
            reassertTopmost: false);
    }

    public void ClearReactionBadge()
    {
        if (_disposed)
        {
            return;
        }

        _fxWindow.ClearReactionBadge();
    }

    /// <summary>
    /// Plays a brief non-disruptive ambient/weather reaction pose using a BehaviorPriority.WeatherReact
    /// lease. Never overrides an active UserDrag and automatically clears when the lease expires.
    /// </summary>
    public bool TryPlayAmbientReactionPose(CharacterIntent intent, double durationSec)
    {
        if (_disposed || _isHidden || IsBeingDragged)
        {
            return false;
        }

        double clampedSec = Math.Clamp(durationSec, 0.5, 4.0);
        IDisposable? lease = AcquireBehavior(AmbientReactionOwnerId, BehaviorPriority.WeatherReact, TimeSpan.FromSeconds(clampedSec));
        if (lease is null)
        {
            return false;
        }

        _ambientReactionLease?.Dispose();
        _ambientReactionLease = lease;
        _brain.SetExternalIntent(intent);
        return true;
    }

    public void ClearAmbientReactionPose()
    {
        if (_ambientReactionLease is not null)
        {
            _ambientReactionLease.Dispose();
            _ambientReactionLease = null;
        }

        _arbiter.Release(AmbientReactionOwnerId);
        if (_vfxPoseLease is null && _assistantPoseLease is null)
        {
            _brain.SetExternalIntent(null);
        }
    }

    /// <summary>
    /// Plays a brief Stage 3 cinematic VFX character pose (beam/attack/charge/cheer)
    /// without ever overriding an active UserDrag. Automatically clears on expiry or drag start.
    /// </summary>
    public bool TryPlayVfxPose(CharacterIntent intent, double durationSec)
    {
        if (_disposed || _isHidden || IsBeingDragged)
        {
            return false;
        }

        double clampedSec = Math.Clamp(durationSec, 0.35, 3.5);
        IDisposable? lease = AcquireBehavior(VfxPoseOwnerId, BehaviorPriority.WeatherReact, TimeSpan.FromSeconds(clampedSec));
        if (lease is null)
        {
            return false;
        }

        _vfxPoseLease?.Dispose();
        _vfxPoseLease = lease;
        _brain.SetExternalIntent(intent);
        return true;
    }

    public void ClearVfxPose()
    {
        if (_vfxPoseLease is not null)
        {
            _vfxPoseLease.Dispose();
            _vfxPoseLease = null;
        }

        _arbiter.Release(VfxPoseOwnerId);
        if (_ambientReactionLease is null && _assistantPoseLease is null)
        {
            _brain.SetExternalIntent(null);
        }
    }

    /// <summary>
    /// Holds a Stage 4 assistant pose (think / talk / point) while its speech bubble is up, via a
    /// BehaviorPriority.AssistantSpeech lease. Never starts during a drag; expires on its own after the TTL.
    /// </summary>
    public bool TryPlayAssistantPose(CharacterIntent intent, double ttlSec)
    {
        if (_disposed || _isHidden || IsBeingDragged)
        {
            return false;
        }

        // Re-acquiring under the same owner replaces the old lease and refreshes its TTL.
        double clampedSec = Math.Clamp(ttlSec, 1.0, 120.0);
        IDisposable? lease = AcquireBehavior(AssistantPoseOwnerId, BehaviorPriority.AssistantSpeech, TimeSpan.FromSeconds(clampedSec));
        if (lease is null)
        {
            return false;
        }

        IDisposable? previous = _assistantPoseLease;
        _assistantPoseLease = lease;
        previous?.Dispose();
        _brain.SetExternalIntent(intent);
        return true;
    }

    public void ClearAssistantPose()
    {
        if (_assistantPoseLease is not null)
        {
            _assistantPoseLease.Dispose();
            _assistantPoseLease = null;
        }

        _arbiter.Release(AssistantPoseOwnerId);
        if (_ambientReactionLease is null && _vfxPoseLease is null)
        {
            _brain.SetExternalIntent(null);
        }
    }

    public void SetGhostMode(bool ghost)
    {
        if (_ghostMode == ghost)
        {
            return;
        }

        _ghostMode = ghost;
        _window.SetGhostMode(ghost);
        if (ghost)
        {
            _fxWindow.HideFx();
        }
    }

    public void SetVisible(bool visible)
    {
        bool hide = !visible;
        if (_isHidden == hide)
        {
            return;
        }

        _isHidden = hide;
        if (hide)
        {
            _window.HideCharacter();
            _fxWindow.HideFx();
        }
        else
        {
            _window.EnsureShown();
            RenderCurrentFrame(0.0, _clockSec(), forceTopmost: true);
        }
    }

    public void ReassertTopmost()
    {
        if (_disposed || _isHidden)
        {
            return;
        }

        _window.PositionSynchronizedPx(
            _body.PositionPx,
            _loadedSkin.Definition.FootAnchorRatio,
            _body.MonitorScale,
            _fxWindow,
            reassertTopmost: true);
    }

    public void Step(double dtSec, double timestampSec, PlatformMap map, PlatformMap? previousMap)
    {
        if (_disposed)
        {
            return;
        }

        // Release expired ambient/VFX reaction poses cleanly so Stage 1 autonomy resumes.
        if (_ambientReactionLease is not null && !_arbiter.IsOwnedBy(AmbientReactionOwnerId))
        {
            _ambientReactionLease.Dispose();
            _ambientReactionLease = null;
            if (_vfxPoseLease is null && _assistantPoseLease is null)
            {
                _brain.SetExternalIntent(null);
            }
        }

        if (_vfxPoseLease is not null && !_arbiter.IsOwnedBy(VfxPoseOwnerId))
        {
            _vfxPoseLease.Dispose();
            _vfxPoseLease = null;
            if (_ambientReactionLease is null && _assistantPoseLease is null)
            {
                _brain.SetExternalIntent(null);
            }
        }

        if (_assistantPoseLease is not null && !_arbiter.IsOwnedBy(AssistantPoseOwnerId))
        {
            _assistantPoseLease.Dispose();
            _assistantPoseLease = null;
            if (_ambientReactionLease is null && _vfxPoseLease is null)
            {
                _brain.SetExternalIntent(null);
            }
        }

        CharacterBrainState prevState = _brain.State;
        BrainOutput output = _brain.Step(dtSec, timestampSec, map, previousMap);

        SyncWatchedWindow();
        DispatchBrainVfxAndSfx(output, prevState);
        CheckPendingMoveCompletion();

        if (!_isHidden)
        {
            RenderCurrentFrame(dtSec, timestampSec, forceTopmost: false);
            NotifySpeechAnchorIfMoved();
        }
    }

    private void ApplySkinMetrics()
    {
        double scale = Math.Clamp(_loadedSkin.Definition.DefaultScale, 0.4, 2.0);
        double wDip = _loadedSkin.Meta.FrameWidth * scale;
        double hDip = _loadedSkin.Meta.FrameHeight * scale;

        _window.SetSpriteSizeDip(wDip, hDip);
        _fxWindow.SetSpriteSizeDip(wDip, hDip);

        uint accent = _loadedSkin.Definition.ParseAccentArgb();
        _brain.AccentArgb = accent;
        _brain.PrefersTeleport = _loadedSkin.Definition.PrefersTeleport;
        _fxWindow.SetAccentArgb(accent);

        _body.WidthPx = wDip * 0.55;
        _body.HeightPx = hDip * 0.85;
    }

    private void RenderCurrentFrame(double dtSec, double timestampSec, bool forceTopmost)
    {
        string animKey = _brain.CurrentIntent.ToAnimationKey();
        LoadedSpriteAnim anim = _loadedSkin.ResolveAnimation(animKey);

        if (!string.Equals(anim.Def.Name, _lastAnimName, StringComparison.OrdinalIgnoreCase))
        {
            _lastAnimName = anim.Def.Name;
            _animTimeSec = 0.0;
        }
        else
        {
            _animTimeSec += dtSec;
        }

        double fps = Math.Max(1.0, anim.Def.Fps);
        int totalFrames = anim.Frames.Length;
        int frameIndex = (int)(_animTimeSec * fps);
        frameIndex = anim.Def.Loop
            ? frameIndex % totalFrames
            : Math.Clamp(frameIndex, 0, totalFrames - 1);

        BitmapSource frame = anim.Frames[frameIndex];

        // Procedural walk bob, sit crouch, drag sway, and airborne tilt.
        double bobY = 0.0;
        double tiltDeg = 0.0;

        switch (_brain.State)
        {
            case CharacterBrainState.Walk:
                bobY = -Math.Abs(Math.Sin(timestampSec * 12.0)) * 4.5;
                break;

            case CharacterBrainState.Sit:
                bobY = 3.0;
                break;

            case CharacterBrainState.Dragged:
                tiltDeg = Math.Sin(timestampSec * 9.0) * 8.0;
                break;

            case CharacterBrainState.Jump:
            case CharacterBrainState.Fall:
            case CharacterBrainState.Thrown:
                tiltDeg = Math.Clamp(_body.VelocityPxPerSec.X / 45.0, -22.0, 22.0);
                break;
        }

        _window.UpdateVisual(frame, _body.FacingLeft, tiltDeg, bobY);

        // Update companion click-through aura / afterimage FX window.
        if (_ghostMode)
        {
            _fxWindow.HideFx();
        }
        else
        {
            bool showAura = IsDbzSkin && (_brain.State is CharacterBrainState.Celebrate or CharacterBrainState.TeleportZip or CharacterBrainState.Jump or CharacterBrainState.Thrown or CharacterBrainState.Idle or CharacterBrainState.Walk);
            double auraIntensity = _brain.State switch
            {
                CharacterBrainState.Celebrate => 1.30,
                CharacterBrainState.TeleportZip => 1.25,
                CharacterBrainState.Jump or CharacterBrainState.Thrown => 0.95,
                CharacterBrainState.Walk => 0.65,
                _ => 0.45
            };

            double speed = _body.VelocityPxPerSec.Length;
            bool showAfterimage = _brain.State == CharacterBrainState.TeleportZip || speed > 550.0 * _body.MonitorScale;
            double afterOffset = _body.FacingLeft ? 14.0 : -14.0;
            double afterOpacity = showAfterimage ? 0.34 : 0.0;

            _fxWindow.UpdateAura(
                timestampSec,
                showAura,
                auraIntensity,
                showAfterimage ? frame : null,
                _body.FacingLeft,
                afterOffset,
                afterOpacity);
        }

        _window.PositionSynchronizedPx(
            _body.PositionPx,
            _loadedSkin.Definition.FootAnchorRatio,
            _body.MonitorScale,
            _fxWindow,
            reassertTopmost: forceTopmost);
    }

    private void DispatchBrainVfxAndSfx(BrainOutput output, CharacterBrainState prevState)
    {
        for (int i = 0; i < output.VfxEvents.Count; i++)
        {
            VfxEvent ev = output.VfxEvents[i];
            _vfxBus.Emit(ev);

            switch (ev.Kind)
            {
                case VfxKind.TeleportBurst:
                    _audio.PlaySfx("dbz_teleport", 0.8);
                    break;
                case VfxKind.OdmWireAnchor:
                    _audio.PlaySfx("aot_wire", 0.8);
                    break;
                case VfxKind.Shockwave:
                    _audio.PlaySfx(IsDbzSkin ? "dbz_clash" : "aot_impact", 0.85);
                    break;
            }
        }

        // Play landing spark & impact thud when landing from thrown/fast fall.
        if (_body.LandedThisStep && prevState is CharacterBrainState.Thrown or CharacterBrainState.Fall)
        {
            _vfxBus.Emit(VfxEvent.Spark(_body.PositionPx, source: "stage1", accentArgb: _brain.AccentArgb, durationSec: 0.25));
            if (prevState == CharacterBrainState.Thrown)
            {
                _audio.PlaySfx("aot_impact", 0.65);
            }
        }

        if (output.State == CharacterBrainState.Celebrate && prevState != CharacterBrainState.Celebrate)
        {
            _audio.PlaySfx(IsDbzSkin ? "dbz_aura" : "aot_gas", 0.75);
        }
    }

    private void SyncWatchedWindow()
    {
        nint currentHwnd = _body.AttachedHwnd;
        if (currentHwnd == _watchedHwnd)
        {
            return;
        }

        if (_watchedHwnd != 0)
        {
            _windowTracker.Unwatch(_watchedHwnd);
        }

        _watchedHwnd = currentHwnd;
        if (_watchedHwnd != 0)
        {
            _windowTracker.Watch(_watchedHwnd);
        }
    }

    private PxPoint ComputeSpeechAnchorPx(double scale)
    {
        double s = Math.Max(0.5, scale);
        double spriteH = _window.SpriteHeightDip * s;
        double topY = _body.PositionPx.Y - (spriteH * _loadedSkin.Definition.FootAnchorRatio);
        return new PxPoint(_body.PositionPx.X, topY);
    }

    private void NotifySpeechAnchorIfMoved()
    {
        double scale = Math.Max(0.5, _body.MonitorScale);
        PxPoint anchor = ComputeSpeechAnchorPx(scale);
        double thresholdPx = 0.5 * scale;

        if (!_hasReportedSpeechAnchor || anchor.DistanceTo(_lastReportedSpeechAnchorPx) > thresholdPx)
        {
            _hasReportedSpeechAnchor = true;
            _lastReportedSpeechAnchorPx = anchor;
            SpeechAnchorMoved?.Invoke(anchor);
        }
    }

    private void CheckPendingMoveCompletion()
    {
        if (_pendingMoveTcs is null)
        {
            return;
        }

        bool arrived = _brain.State is CharacterBrainState.Idle or CharacterBrainState.Sit or CharacterBrainState.Celebrate
            && _body.PositionPx.DistanceTo(_pendingMoveTargetPx) <= 24.0 * Math.Max(0.5, _body.MonitorScale);

        if (arrived || _brain.State == CharacterBrainState.Dragged)
        {
            TaskCompletionSource<bool> tcs = _pendingMoveTcs;
            _pendingMoveTcs = null;
            _pendingMoveCtr.Dispose();
            tcs.TrySetResult(true);
        }
    }

    private void CancelPendingMove()
    {
        if (_pendingMoveTcs is not null)
        {
            _pendingMoveTcs.TrySetCanceled();
            _pendingMoveTcs = null;
            _pendingMoveCtr.Dispose();
        }
    }

    private void OnWindowDragStarted(PxPoint feetPx)
    {
        // UserDrag always wins immediately over any active ambient/weather/VFX/assistant pose.
        ClearAmbientReactionPose();
        ClearVfxPose();
        ClearAssistantPose();
        _brain.BeginDrag(feetPx, _clockSec());
    }

    private void OnWindowDragMoved(PxPoint feetPx)
    {
        _brain.UpdateDrag(feetPx, _clockSec());
    }

    private void OnWindowDragEnded()
    {
        _brain.EndDrag(_clockSec(), _body.MonitorScale);
    }

    private bool IsDbzSkin =>
        string.Equals(_loadedSkin.Definition.Series, "dbz", StringComparison.OrdinalIgnoreCase);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ClearAmbientReactionPose();
        ClearVfxPose();
        ClearAssistantPose();
        CancelPendingMove();

        if (_watchedHwnd != 0)
        {
            _windowTracker.Unwatch(_watchedHwnd);
            _watchedHwnd = 0;
        }

        _fxWindow.Close();
        _window.Close();
    }
}
