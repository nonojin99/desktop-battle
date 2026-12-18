using DesktopCompanion.Core.Contracts;

namespace DesktopCompanion.Core.Physics;

/// <summary>
/// Finite-state machine states for Stage 1 autonomous desktop companion behavior.
/// </summary>
public enum CharacterBrainState
{
    Idle = 0,
    Walk = 1,
    Sit = 2,
    EdgeHang = 3,
    Jump = 4,
    Fall = 5,
    Dragged = 6,
    Thrown = 7,
    TeleportZip = 8,
    Climb = 9,
    Celebrate = 10
}

/// <summary>
/// Frame output produced by <see cref="CharacterBrain.Step"/> for rendering and VFX dispatch.
/// </summary>
public sealed record BrainOutput(
    CharacterBrainState State,
    CharacterIntent Intent,
    string AnimationKey,
    bool FacingLeft,
    IReadOnlyList<VfxEvent> VfxEvents);

/// <summary>
/// Pure deterministic FSM driving a <see cref="CharacterBody"/> across <see cref="PlatformMap"/>
/// ledges, honoring <see cref="BehaviorArbiter"/> priority leases, drag/throw interactions,
/// window shake-offs, edge hangs, climbs, jumps, and teleport/ODM transitions.
/// </summary>
public sealed class CharacterBrain
{
    private const string DragLeaseOwner = "user.drag";
    private const string IdleLeaseOwner = "brain.idle";

    private readonly Random _rng;
    private readonly List<VfxEvent> _pendingVfx = new(4);

    private IDisposable? _dragLease;
    private double _stateTimerSec;
    private double _stateDurationSec;

    // Walk state targets.
    private double _walkTargetX;
    private bool _hangAtEdgeOnArrival;

    // Teleport / ODM zip state.
    private MoveStyle _zipStyle;
    private PxPoint _zipOriginPx;
    private PxPoint _zipTargetPx;
    private CharacterIntent _zipArriveIntent = CharacterIntent.Idle;

    // Climb state.
    private nint _climbHwnd;
    private int _climbSide;
    private double _climbTargetY;

    // Explicit intent override when an external owner holds a higher-priority lease.
    private CharacterIntent? _externalIntentOverride;

    public CharacterBody Body { get; }

    public BehaviorArbiter Arbiter { get; }

    public ShakeDetector ShakeDetector { get; }

    public ThrowEstimator ThrowEstimator { get; }

    public CharacterBrainState State { get; private set; } = CharacterBrainState.Idle;

    public CharacterIntent CurrentIntent { get; private set; } = CharacterIntent.Idle;

    public double WalkSpeedPxPerSec { get; set; } = 110.0;

    public double ClimbSpeedPxPerSec { get; set; } = 95.0;

    public bool PrefersTeleport { get; set; } = true;

    public uint AccentArgb { get; set; } = 0xFFFFD54Fu;

    public CharacterBrain(
        CharacterBody body,
        BehaviorArbiter arbiter,
        ShakeDetector? shakeDetector = null,
        ThrowEstimator? throwEstimator = null,
        int? randomSeed = null,
        bool prefersTeleport = true)
    {
        Body = body ?? throw new ArgumentNullException(nameof(body));
        Arbiter = arbiter ?? throw new ArgumentNullException(nameof(arbiter));
        ShakeDetector = shakeDetector ?? new ShakeDetector();
        ThrowEstimator = throwEstimator ?? new ThrowEstimator();
        _rng = randomSeed.HasValue ? new Random(randomSeed.Value) : new Random();
        PrefersTeleport = prefersTeleport;
        _stateDurationSec = 2.0;
    }

    public void SetExternalIntent(CharacterIntent? intent)
    {
        _externalIntentOverride = intent;
    }

    public void BeginDrag(PxPoint pointerPx, double timestampSec)
    {
        _dragLease?.Dispose();
        _dragLease = Arbiter.TryAcquire(DragLeaseOwner, BehaviorPriority.UserDrag);
        ThrowEstimator.Reset();
        ThrowEstimator.AddSample(pointerPx, timestampSec);
        ShakeDetector.Reset();
        Body.BeginDrag(pointerPx);
        TransitionTo(CharacterBrainState.Dragged, durationSec: 0.0);
    }

    public void UpdateDrag(PxPoint pointerPx, double timestampSec)
    {
        if (State != CharacterBrainState.Dragged)
        {
            return;
        }

        ThrowEstimator.AddSample(pointerPx, timestampSec);
        Body.UpdateDrag(pointerPx);
    }

    public PxPoint EndDrag(double timestampSec, double scale = 1.0)
    {
        PxPoint releaseVel = ThrowEstimator.EstimateVelocity(timestampSec, scale);
        _dragLease?.Dispose();
        _dragLease = null;

        if (State != CharacterBrainState.Dragged)
        {
            return PxPoint.Zero;
        }

        Body.ReleaseDrag(releaseVel, scale);
        double throwThreshold = 120.0 * (scale > 0.0 ? scale : 1.0);
        if (releaseVel.Length >= throwThreshold)
        {
            TransitionTo(CharacterBrainState.Thrown, durationSec: 0.0);
        }
        else
        {
            TransitionTo(CharacterBrainState.Fall, durationSec: 0.0);
        }

        return releaseVel;
    }

    public void RequestMoveTo(
        PxPoint targetPx,
        MoveStyle style,
        CharacterIntent arriveIntent = CharacterIntent.Idle)
    {
        double scale = Body.MonitorScale > 0.0 ? Body.MonitorScale : 1.0;
        Body.FacingLeft = targetPx.X < Body.PositionPx.X;

        switch (style)
        {
            case MoveStyle.Walk:
                _walkTargetX = targetPx.X;
                _hangAtEdgeOnArrival = false;
                TransitionTo(CharacterBrainState.Walk, durationSec: 5.0);
                break;

            case MoveStyle.Jump:
                if (Ballistics.TrySolveJumpArc(Body.PositionPx, targetPx, Body.GravityPxPerSec2, out BallisticSolution sol, scale))
                {
                    Body.Launch(sol.LaunchVelocityPxPerSec);
                    TransitionTo(CharacterBrainState.Jump, durationSec: sol.FlightTimeSec + 0.5);
                }
                else
                {
                    StartTeleportOrZip(targetPx, PrefersTeleport ? MoveStyle.Teleport : MoveStyle.OdmWireZip, arriveIntent);
                }
                break;

            case MoveStyle.OdmWireZip:
            case MoveStyle.Teleport:
                StartTeleportOrZip(targetPx, style, arriveIntent);
                break;
        }
    }

    public void TriggerEdgeHang(nint hwnd, int side, PxPoint hangPosPx, double hangDurationSec = 1.6)
    {
        Body.AttachToEdgeHang(hwnd, side, hangPosPx);
        TransitionTo(CharacterBrainState.EdgeHang, durationSec: Math.Max(0.2, hangDurationSec));
    }

    public void TriggerCelebrate(double durationSec = 1.5)
    {
        Body.VelocityPxPerSec = PxPoint.Zero;
        TransitionTo(CharacterBrainState.Celebrate, durationSec: Math.Max(0.2, durationSec));
    }

    public void TriggerClimb(nint hwnd, int side, double targetTopY)
    {
        _climbHwnd = hwnd;
        _climbSide = side < 0 ? -1 : 1;
        _climbTargetY = targetTopY;
        Body.FacingLeft = _climbSide > 0;
        TransitionTo(CharacterBrainState.Climb, durationSec: 4.0);
    }

    /// <summary>
    /// Advances the brain FSM and underlying physics body by <paramref name="dtSec"/>.
    /// </summary>
    public BrainOutput Step(
        double dtSec,
        double timestampSec,
        PlatformMap map,
        PlatformMap? previousMap = null)
    {
        ArgumentNullException.ThrowIfNull(map);

        Arbiter.PruneExpired(timestampSec);

        if (dtSec < 0.0 || double.IsNaN(dtSec))
        {
            dtSec = 0.0;
        }

        _stateTimerSec += dtSec;
        double scale = map.GetDpiScaleAt(Body.PositionPx);

        // 1. Check for window shake-off while grounded on an application window.
        if (State is CharacterBrainState.Idle or CharacterBrainState.Walk or CharacterBrainState.Sit or CharacterBrainState.Celebrate &&
            Body.IsGrounded &&
            Body.AttachedHwnd != 0 &&
            map.WindowsByHwnd.TryGetValue(Body.AttachedHwnd, out WindowSnapshot? attachedWin))
        {
            ShakeResult shake = ShakeDetector.Update(Body.AttachedHwnd, attachedWin.BoundsPx.Left, timestampSec, scale);
            if (shake.Triggered)
            {
                Body.ApplyShakeOffImpulse(shake.ImpulsePxPerSec);
                _pendingVfx.Add(VfxEvent.Shockwave(Body.PositionPx, source: "stage1", accentArgb: AccentArgb, durationSec: 0.35));
                TransitionTo(CharacterBrainState.Thrown, durationSec: 0.0);
            }
        }
        else if (State is not CharacterBrainState.EdgeHang)
        {
            ShakeDetector.Reset();
        }

        // 2. Drive state-specific kinematics and physics stepping.
        switch (State)
        {
            case CharacterBrainState.Dragged:
                // Position is driven directly by UpdateDrag.
                break;

            case CharacterBrainState.TeleportZip:
                StepTeleportZip(dtSec, map);
                break;

            case CharacterBrainState.Climb:
                StepClimb(dtSec, map, scale);
                break;

            case CharacterBrainState.EdgeHang:
                Body.Step(dtSec, map, previousMap);
                if (!Body.IsEdgeHanging)
                {
                    TransitionTo(CharacterBrainState.Fall, durationSec: 0.0);
                }
                else if (_stateTimerSec >= _stateDurationSec)
                {
                    if (Body.AttachedHwnd != 0 && map.WindowsByHwnd.TryGetValue(Body.AttachedHwnd, out WindowSnapshot? win))
                    {
                        TriggerClimb(Body.AttachedHwnd, Body.EdgeHangSide, win.BoundsPx.Top);
                    }
                    else
                    {
                        Body.DetachEdgeHang();
                        TransitionTo(CharacterBrainState.Fall, durationSec: 0.0);
                    }
                }
                break;

            case CharacterBrainState.Walk:
                StepWalk(dtSec, map, previousMap, scale);
                break;

            case CharacterBrainState.Sit:
                Body.ApplyGroundFriction = true;
                Body.Step(dtSec, map, previousMap);
                if (!Body.IsGrounded)
                {
                    TransitionTo(CharacterBrainState.Fall, durationSec: 0.0);
                }
                else if (_stateTimerSec >= _stateDurationSec)
                {
                    TransitionTo(CharacterBrainState.Idle, durationSec: NextDuration(1.5, 3.0));
                }
                break;

            case CharacterBrainState.Celebrate:
                Body.ApplyGroundFriction = true;
                Body.Step(dtSec, map, previousMap);
                if (!Body.IsGrounded)
                {
                    TransitionTo(CharacterBrainState.Fall, durationSec: 0.0);
                }
                else if (_stateTimerSec >= _stateDurationSec)
                {
                    TransitionTo(CharacterBrainState.Idle, durationSec: NextDuration(1.5, 3.0));
                }
                break;

            case CharacterBrainState.Jump:
                Body.ApplyGroundFriction = true;
                Body.Step(dtSec, map, previousMap);
                if (Body.IsGrounded)
                {
                    TransitionTo(CharacterBrainState.Idle, durationSec: NextDuration(1.5, 3.5));
                }
                else if (Body.VelocityPxPerSec.Y > 0.0)
                {
                    TransitionTo(CharacterBrainState.Fall, durationSec: 0.0);
                }
                break;

            case CharacterBrainState.Fall:
                Body.ApplyGroundFriction = true;
                Body.Step(dtSec, map, previousMap);
                if (Body.IsGrounded)
                {
                    TransitionTo(CharacterBrainState.Idle, durationSec: NextDuration(1.2, 3.0));
                }
                break;

            case CharacterBrainState.Thrown:
                Body.ApplyGroundFriction = true;
                Body.Step(dtSec, map, previousMap);
                if (Body.IsGrounded)
                {
                    TransitionTo(CharacterBrainState.Idle, durationSec: NextDuration(1.2, 2.5));
                }
                break;

            case CharacterBrainState.Idle:
            default:
                Body.ApplyGroundFriction = true;
                Body.Step(dtSec, map, previousMap);
                if (!Body.IsGrounded)
                {
                    TransitionTo(CharacterBrainState.Fall, durationSec: 0.0);
                }
                else if (_stateTimerSec >= _stateDurationSec && CanRunAutonomousWander())
                {
                    ChooseAutonomousAction(map, scale);
                }
                break;
        }

        CurrentIntent = ResolveIntent();
        IReadOnlyList<VfxEvent> vfxOut;
        if (_pendingVfx.Count == 0)
        {
            vfxOut = Array.Empty<VfxEvent>();
        }
        else
        {
            vfxOut = _pendingVfx.ToArray();
            _pendingVfx.Clear();
        }

        return new BrainOutput(
            State,
            CurrentIntent,
            CurrentIntent.ToAnimationKey(),
            Body.FacingLeft,
            vfxOut);
    }

    private void StepWalk(double dtSec, PlatformMap map, PlatformMap? previousMap, double scale)
    {
        double dir = _walkTargetX >= Body.PositionPx.X ? 1.0 : -1.0;
        double dist = Math.Abs(_walkTargetX - Body.PositionPx.X);
        double speed = WalkSpeedPxPerSec * scale;

        Body.FacingLeft = dir < 0.0;
        Body.ApplyGroundFriction = false;
        Body.VelocityPxPerSec = new PxPoint(dir * speed, 0.0);
        Body.Step(dtSec, map, previousMap);

        if (!Body.IsGrounded)
        {
            // Stepped off a non-taskbar window ledge: optionally grab the edge or fall.
            TransitionTo(CharacterBrainState.Fall, durationSec: 0.0);
            return;
        }

        // Check window edge boundary behavior.
        if (Body.CurrentSegment is { IsTaskbar: false } seg)
        {
            double edgeMargin = 6.0 * scale;
            bool atLeft = Body.PositionPx.X <= seg.X0 + edgeMargin && dir < 0.0;
            bool atRight = Body.PositionPx.X >= seg.X1 - edgeMargin && dir > 0.0;

            if (atLeft || atRight)
            {
                Body.VelocityPxPerSec = PxPoint.Zero;
                Body.ApplyGroundFriction = true;

                if (_hangAtEdgeOnArrival && seg.Hwnd != 0)
                {
                    int side = atLeft ? -1 : 1;
                    double hangX = atLeft ? seg.X0 : seg.X1;
                    TriggerEdgeHang(seg.Hwnd, side, new PxPoint(hangX, seg.Y + (20.0 * scale)), hangDurationSec: NextDuration(1.2, 2.2));
                }
                else
                {
                    TransitionTo(CharacterBrainState.Sit, durationSec: NextDuration(2.0, 4.0));
                }

                return;
            }
        }

        if (dist <= Math.Max(4.0 * scale, speed * dtSec) || Body.HitWallThisStep || _stateTimerSec >= _stateDurationSec)
        {
            Body.VelocityPxPerSec = PxPoint.Zero;
            Body.ApplyGroundFriction = true;
            TransitionTo(CharacterBrainState.Idle, durationSec: NextDuration(1.5, 3.5));
        }
    }

    private void StepTeleportZip(double dtSec, PlatformMap map)
    {
        double duration = Math.Max(0.12, _stateDurationSec);
        double t = Math.Clamp(_stateTimerSec / duration, 0.0, 1.0);

        if (_zipStyle == MoveStyle.OdmWireZip)
        {
            // Smooth high-speed grapple zip toward anchor.
            Body.PositionPx = PxPoint.Lerp(_zipOriginPx, _zipTargetPx, t);
            Body.VelocityPxPerSec = PxPoint.Zero;
        }

        if (t >= 1.0)
        {
            Body.TeleportTo(_zipTargetPx, map);
            if (_zipStyle == MoveStyle.Teleport)
            {
                _pendingVfx.Add(VfxEvent.TeleportBurst(_zipTargetPx, _zipTargetPx, source: "stage1", accentArgb: AccentArgb, durationSec: 0.30));
            }

            if (_zipArriveIntent == CharacterIntent.Cheer)
            {
                TransitionTo(CharacterBrainState.Celebrate, durationSec: 1.4);
            }
            else if (Body.IsGrounded)
            {
                TransitionTo(CharacterBrainState.Idle, durationSec: NextDuration(1.5, 3.0));
            }
            else
            {
                TransitionTo(CharacterBrainState.Fall, durationSec: 0.0);
            }
        }
    }

    private void StepClimb(double dtSec, PlatformMap map, double scale)
    {
        if (_climbHwnd == 0 ||
            !map.WindowsByHwnd.TryGetValue(_climbHwnd, out WindowSnapshot? win) ||
            win.IsMinimized || win.IsMaximized || win.IsFullscreen || win.IsCloaked)
        {
            Body.DetachEdgeHang();
            TransitionTo(CharacterBrainState.Fall, durationSec: 0.0);
            return;
        }

        double sideX = _climbSide < 0 ? win.BoundsPx.Left : win.BoundsPx.Right;
        double topY = win.BoundsPx.Top;
        double nextY = Math.Max(topY, Body.PositionPx.Y - (ClimbSpeedPxPerSec * scale * dtSec));
        Body.PositionPx = new PxPoint(sideX, nextY);

        if (nextY <= topY + 1.0)
        {
            // Step onto the top ledge safely inward by 16px.
            double inwardX = _climbSide < 0
                ? Math.Min(win.BoundsPx.Right - 4.0, win.BoundsPx.Left + (16.0 * scale))
                : Math.Max(win.BoundsPx.Left + 4.0, win.BoundsPx.Right - (16.0 * scale));
            Body.TeleportTo(new PxPoint(inwardX, topY), map);
            TransitionTo(CharacterBrainState.Idle, durationSec: NextDuration(1.5, 3.0));
        }
    }

    private void StartTeleportOrZip(PxPoint targetPx, MoveStyle style, CharacterIntent arriveIntent)
    {
        _zipStyle = style;
        _zipOriginPx = Body.PositionPx;
        _zipTargetPx = targetPx;
        _zipArriveIntent = arriveIntent;

        if (style == MoveStyle.OdmWireZip)
        {
            _pendingVfx.Add(VfxEvent.OdmWireAnchor(_zipOriginPx, _zipTargetPx, source: "stage1", accentArgb: 0xFFE0F7FAu, durationSec: 0.40));
            double dist = _zipOriginPx.DistanceTo(_zipTargetPx);
            double zipDuration = Math.Clamp(dist / 1400.0, 0.16, 0.45);
            TransitionTo(CharacterBrainState.TeleportZip, durationSec: zipDuration);
        }
        else
        {
            _pendingVfx.Add(VfxEvent.TeleportBurst(_zipOriginPx, _zipTargetPx, source: "stage1", accentArgb: AccentArgb, durationSec: 0.35));
            TransitionTo(CharacterBrainState.TeleportZip, durationSec: 0.22);
        }
    }

    private void ChooseAutonomousAction(PlatformMap map, double scale)
    {
        using IDisposable? idleLease = Arbiter.TryAcquire(IdleLeaseOwner, BehaviorPriority.IdleWander, TimeSpan.FromSeconds(0.1));
        if (idleLease is null)
        {
            return;
        }

        double roll = _rng.NextDouble();

        // 1. Try jumping or teleporting/zipping to another walkable ledge.
        if (roll < 0.30 && map.AllWalkableSegments.Count > 1)
        {
            PxSegment? targetSeg = PickOtherLedge(map);
            if (targetSeg is { } seg)
            {
                double margin = Math.Min(16.0 * scale, seg.Length * 0.25);
                double targetX = seg.X0 + margin + (_rng.NextDouble() * Math.Max(0.0, seg.Length - (2.0 * margin)));
                var targetPx = new PxPoint(targetX, seg.Y);

                MoveStyle style = Ballistics.SelectTravelStyle(
                    Body.PositionPx,
                    targetPx,
                    Body.GravityPxPerSec2,
                    scale,
                    PrefersTeleport,
                    out BallisticSolution jumpSol);

                if (style == MoveStyle.Jump && jumpSol.IsReachable)
                {
                    Body.Launch(jumpSol.LaunchVelocityPxPerSec);
                    TransitionTo(CharacterBrainState.Jump, durationSec: jumpSol.FlightTimeSec + 0.5);
                    return;
                }

                if (style is MoveStyle.Teleport or MoveStyle.OdmWireZip)
                {
                    StartTeleportOrZip(targetPx, style, CharacterIntent.Idle);
                    return;
                }
            }
        }

        // 2. Sit briefly on current ledge.
        if (roll < 0.48)
        {
            TransitionTo(CharacterBrainState.Sit, durationSec: NextDuration(2.0, 4.5));
            return;
        }

        // 3. Walk along current segment.
        if (Body.CurrentSegment is { } cur && cur.Length > 24.0 * scale)
        {
            double pad = Math.Min(12.0 * scale, cur.Length * 0.2);
            _walkTargetX = cur.X0 + pad + (_rng.NextDouble() * Math.Max(0.0, cur.Length - (2.0 * pad)));
            _hangAtEdgeOnArrival = !cur.IsTaskbar && _rng.NextDouble() < 0.25;
            TransitionTo(CharacterBrainState.Walk, durationSec: NextDuration(2.0, 5.0));
            return;
        }

        // Fallback: stay idle.
        TransitionTo(CharacterBrainState.Idle, durationSec: NextDuration(1.5, 3.0));
    }

    private PxSegment? PickOtherLedge(PlatformMap map)
    {
        IReadOnlyList<PxSegment> pool = map.WindowLedges.Count > 0 ? map.WindowLedges : map.AllWalkableSegments;
        PxSegment? best = null;
        int seen = 0;

        for (int i = 0; i < pool.Count; i++)
        {
            PxSegment seg = pool[i];
            if (Body.CurrentSegment is { } cur && seg.Hwnd == cur.Hwnd && Math.Abs(seg.Y - cur.Y) < 2.0)
            {
                continue;
            }

            seen++;
            if (_rng.Next(seen) == 0)
            {
                best = seg;
            }
        }

        return best;
    }

    private bool CanRunAutonomousWander()
    {
        BehaviorPriority? current = Arbiter.CurrentPriority;
        return current is null || current.Value <= BehaviorPriority.IdleWander;
    }

    private CharacterIntent ResolveIntent()
    {
        if (_externalIntentOverride.HasValue &&
            Arbiter.CurrentPriority is { } prio &&
            prio > BehaviorPriority.UserDrag)
        {
            return _externalIntentOverride.Value;
        }

        return State switch
        {
            CharacterBrainState.Idle => CharacterIntent.Idle,
            CharacterBrainState.Walk => CharacterIntent.Walk,
            CharacterBrainState.Sit => CharacterIntent.Sit,
            CharacterBrainState.EdgeHang => CharacterIntent.Hang,
            CharacterBrainState.Climb => CharacterIntent.Hang,
            CharacterBrainState.Jump => CharacterIntent.Jump,
            CharacterBrainState.Fall => CharacterIntent.Fall,
            CharacterBrainState.Dragged => CharacterIntent.Drag,
            CharacterBrainState.Thrown => CharacterIntent.Fall,
            CharacterBrainState.TeleportZip => _zipStyle == MoveStyle.Teleport
                ? CharacterIntent.Charge
                : CharacterIntent.Attack,
            CharacterBrainState.Celebrate => CharacterIntent.Cheer,
            _ => CharacterIntent.Idle
        };
    }

    private void TransitionTo(CharacterBrainState nextState, double durationSec)
    {
        State = nextState;
        _stateTimerSec = 0.0;
        _stateDurationSec = durationSec;
    }

    private double NextDuration(double minSec, double maxSec) =>
        minSec + (_rng.NextDouble() * (maxSec - minSec));
}
