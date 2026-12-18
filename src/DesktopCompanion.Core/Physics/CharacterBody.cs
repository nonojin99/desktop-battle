using DesktopCompanion.Core.Contracts;

namespace DesktopCompanion.Core.Physics;

/// <summary>
/// Deterministic 120Hz fixed-substep kinematic/dynamic physics body in ScreenPx coordinates.
/// Supports swept one-way top-edge landing, moving-window riding, edge-hang detection,
/// wall bounce, screen bottom floor fallback, and DPI-scaled gravity/speed limits.
/// </summary>
public sealed class CharacterBody
{
    public const double FixedStepSec = 1.0 / 120.0;
    public const double DefaultGravityPxPerSec2 = 1800.0;
    public const double DefaultMaxSpeedPxPerSec = 3500.0;

    private const double SubstepEpsilon = 1e-9;
    private const double MaxFrameDtSec = 0.25;
    private const double EdgeThresholdPx = 6.0;
    private const double DetachDownwardSpeedThresholdPxPerSec = 1200.0;

    private double _accumulator;

    public PxPoint PositionPx { get; set; }

    public PxPoint VelocityPxPerSec { get; set; }

    public double WidthPx { get; set; } = 64.0;

    public double HeightPx { get; set; } = 64.0;

    public double GravityPxPerSec2 { get; set; } = DefaultGravityPxPerSec2;

    public double MaxSpeedPxPerSec { get; set; } = DefaultMaxSpeedPxPerSec;

    public double AirDrag { get; set; } = 0.02;

    public double GroundFriction { get; set; } = 8.0;

    public double WallRestitution { get; set; } = 0.35;

    public double FloorRestitution { get; set; } = 0.25;

    public bool IsGrounded { get; private set; }

    public bool IsDragged { get; private set; }

    public bool IsThrown { get; private set; }

    public bool IsEdgeHanging { get; private set; }

    /// <summary>
    /// -1 when hanging on the left edge of a window, +1 on the right edge, 0 when not hanging.
    /// </summary>
    public int EdgeHangSide { get; private set; }

    public nint AttachedHwnd { get; private set; }

    public PxSegment? CurrentSegment { get; private set; }

    public double MonitorScale { get; private set; } = 1.0;

    public bool FacingLeft { get; set; }

    /// <summary>
    /// True during the step in which the body collided with a horizontal monitor wall.
    /// </summary>
    public bool HitWallThisStep { get; private set; }

    /// <summary>
    /// True during the step in which the body impacted a ledge or floor.
    /// </summary>
    public bool LandedThisStep { get; private set; }

    /// <summary>
    /// True when grounded near the left or right boundary of a non-taskbar window ledge.
    /// </summary>
    public bool IsAtWindowEdge =>
        IsGrounded &&
        CurrentSegment is { IsTaskbar: false } seg &&
        (PositionPx.X <= seg.X0 + (EdgeThresholdPx * MonitorScale) ||
         PositionPx.X >= seg.X1 - (EdgeThresholdPx * MonitorScale));

    /// <summary>
    /// Set by the brain when actively walking so ground friction does not brake intended walk velocity.
    /// </summary>
    public bool ApplyGroundFriction { get; set; } = true;

    public CharacterBody(PxPoint initialPositionPx = default)
    {
        PositionPx = initialPositionPx;
    }

    public void BeginDrag(PxPoint positionPx)
    {
        IsDragged = true;
        IsGrounded = false;
        IsThrown = false;
        IsEdgeHanging = false;
        EdgeHangSide = 0;
        AttachedHwnd = 0;
        CurrentSegment = null;
        PositionPx = positionPx;
        VelocityPxPerSec = PxPoint.Zero;
        _accumulator = 0.0;
    }

    public void UpdateDrag(PxPoint positionPx)
    {
        if (!IsDragged)
        {
            return;
        }

        double dx = positionPx.X - PositionPx.X;
        if (Math.Abs(dx) > 0.5)
        {
            FacingLeft = dx < 0;
        }

        PositionPx = positionPx;
        VelocityPxPerSec = PxPoint.Zero;
    }

    public void ReleaseDrag(PxPoint throwVelocityPxPerSec, double scale = 1.0)
    {
        IsDragged = false;
        IsGrounded = false;
        IsEdgeHanging = false;
        EdgeHangSide = 0;
        AttachedHwnd = 0;
        CurrentSegment = null;
        MonitorScale = scale > 0.0 ? scale : MonitorScale;
        VelocityPxPerSec = ClampVelocity(throwVelocityPxPerSec, MonitorScale);
        IsThrown = VelocityPxPerSec.Length > 100.0 * MonitorScale;
        if (Math.Abs(VelocityPxPerSec.X) > 1.0)
        {
            FacingLeft = VelocityPxPerSec.X < 0;
        }
    }

    public void Launch(PxPoint velocityPxPerSec, bool markAsThrown = false)
    {
        IsGrounded = false;
        IsDragged = false;
        IsEdgeHanging = false;
        EdgeHangSide = 0;
        AttachedHwnd = 0;
        CurrentSegment = null;
        IsThrown = markAsThrown;
        VelocityPxPerSec = ClampVelocity(velocityPxPerSec, MonitorScale);
        if (Math.Abs(VelocityPxPerSec.X) > 1.0)
        {
            FacingLeft = VelocityPxPerSec.X < 0;
        }
    }

    public void ApplyShakeOffImpulse(PxPoint impulsePxPerSec)
    {
        Launch(impulsePxPerSec, markAsThrown: true);
    }

    public void AttachToEdgeHang(nint hwnd, int side, PxPoint hangPosPx)
    {
        IsDragged = false;
        IsGrounded = false;
        IsThrown = false;
        IsEdgeHanging = true;
        EdgeHangSide = side < 0 ? -1 : 1;
        AttachedHwnd = hwnd;
        CurrentSegment = null;
        PositionPx = hangPosPx;
        VelocityPxPerSec = PxPoint.Zero;
        FacingLeft = EdgeHangSide > 0;
    }

    public void DetachEdgeHang()
    {
        IsEdgeHanging = false;
        EdgeHangSide = 0;
        AttachedHwnd = 0;
    }

    public void TeleportTo(PxPoint targetPx, PlatformMap? map = null)
    {
        IsDragged = false;
        IsThrown = false;
        IsEdgeHanging = false;
        EdgeHangSide = 0;
        VelocityPxPerSec = PxPoint.Zero;
        PositionPx = targetPx;
        _accumulator = 0.0;

        if (map is not null)
        {
            MonitorScale = map.GetDpiScaleAt(targetPx);
            PxSegment? support = map.FindSupportingSegment(targetPx.X, targetPx.Y, verticalTolerancePx: 4.0);
            if (support is { } seg)
            {
                IsGrounded = true;
                AttachedHwnd = seg.Hwnd;
                CurrentSegment = seg;
                PositionPx = new PxPoint(targetPx.X, seg.Y);
            }
            else
            {
                IsGrounded = false;
                AttachedHwnd = 0;
                CurrentSegment = null;
            }
        }
        else
        {
            IsGrounded = false;
            AttachedHwnd = 0;
            CurrentSegment = null;
        }
    }

    /// <summary>
    /// Advances the body deterministically using 120Hz fixed substeps.
    /// </summary>
    public void Step(double dtSec, PlatformMap map, PlatformMap? previousMap = null)
    {
        ArgumentNullException.ThrowIfNull(map);

        HitWallThisStep = false;
        LandedThisStep = false;

        if (dtSec <= 0.0 || double.IsNaN(dtSec))
        {
            return;
        }

        double clampedDt = Math.Min(dtSec, MaxFrameDtSec);
        MonitorScale = map.GetDpiScaleAt(PositionPx);

        if (IsDragged)
        {
            return;
        }

        // Apply moving / resizing window delta before integrating substeps.
        if (AttachedHwnd != 0 && previousMap is not null)
        {
            ApplyAttachedWindowDelta(clampedDt, map, previousMap);
        }

        if (IsEdgeHanging)
        {
            // Verify window is still present and visible.
            if (AttachedHwnd == 0 ||
                !map.WindowsByHwnd.TryGetValue(AttachedHwnd, out WindowSnapshot? hangWin) ||
                hangWin.IsMinimized || hangWin.IsMaximized || hangWin.IsFullscreen || hangWin.IsCloaked)
            {
                DetachEdgeHang();
            }
            else
            {
                return;
            }
        }

        _accumulator += clampedDt;
        while (_accumulator + SubstepEpsilon >= FixedStepSec)
        {
            StepFixed(FixedStepSec, map);
            _accumulator = Math.Max(0.0, _accumulator - FixedStepSec);
        }
    }

    private void ApplyAttachedWindowDelta(double dtSec, PlatformMap map, PlatformMap previousMap)
    {
        if (!PlatformMap.TryGetWindowDelta(previousMap, map, AttachedHwnd, out PxPoint delta, out _, out WindowSnapshot? currWin) ||
            currWin is null ||
            currWin.IsMinimized ||
            currWin.IsMaximized ||
            currWin.IsFullscreen ||
            currWin.IsCloaked)
        {
            IsGrounded = false;
            IsEdgeHanging = false;
            EdgeHangSide = 0;
            AttachedHwnd = 0;
            CurrentSegment = null;
            return;
        }

        double downwardSpeed = delta.Y / Math.Max(dtSec, FixedStepSec);
        if (IsGrounded && downwardSpeed > DetachDownwardSpeedThresholdPxPerSec * MonitorScale)
        {
            // Window dropped away rapidly: detach and let gravity pull the character.
            IsGrounded = false;
            AttachedHwnd = 0;
            CurrentSegment = null;
            return;
        }

        if (IsEdgeHanging)
        {
            double edgeX = EdgeHangSide < 0 ? currWin.BoundsPx.Left : currWin.BoundsPx.Right;
            PositionPx = new PxPoint(edgeX, PositionPx.Y + delta.Y);
            return;
        }

        // Ride the moving window top edge by exact delta.
        PositionPx = new PxPoint(PositionPx.X + delta.X, currWin.BoundsPx.Top);

        PxSegment? stillSupported = map.FindSupportingSegment(PositionPx.X, PositionPx.Y, AttachedHwnd, verticalTolerancePx: 4.0);
        if (stillSupported is { } seg)
        {
            CurrentSegment = seg;
            PositionPx = new PxPoint(PositionPx.X, seg.Y);
        }
        else
        {
            // Window shrunk away from under feet or became occluded by a front window.
            IsGrounded = false;
            AttachedHwnd = 0;
            CurrentSegment = null;
        }
    }

    private void StepFixed(double stepSec, PlatformMap map)
    {
        MonitorScale = map.GetDpiScaleAt(PositionPx);
        double scale = MonitorScale;

        if (IsGrounded)
        {
            double vx = VelocityPxPerSec.X;
            if (ApplyGroundFriction && Math.Abs(vx) > 0.0)
            {
                double damping = Math.Max(0.0, 1.0 - (GroundFriction * stepSec));
                vx *= damping;
                if (Math.Abs(vx) < 1.0)
                {
                    vx = 0.0;
                }
            }

            double nextX = PositionPx.X + (vx * stepSec);
            PxRect bounds = map.VirtualBoundsPx;
            double halfW = (WidthPx * 0.5) * scale;
            double minX = bounds.Left + halfW;
            double maxX = bounds.Right - halfW;
            if (minX <= maxX)
            {
                if (nextX < minX)
                {
                    nextX = minX;
                    vx = -vx * WallRestitution;
                    HitWallThisStep = true;
                }
                else if (nextX > maxX)
                {
                    nextX = maxX;
                    vx = -vx * WallRestitution;
                    HitWallThisStep = true;
                }
            }

            VelocityPxPerSec = new PxPoint(vx, 0.0);
            PositionPx = new PxPoint(nextX, PositionPx.Y);

            PxSegment? support = map.FindSupportingSegment(PositionPx.X, PositionPx.Y, AttachedHwnd, verticalTolerancePx: 3.5);
            if (support is { } seg)
            {
                CurrentSegment = seg;
                AttachedHwnd = seg.Hwnd;
                PositionPx = new PxPoint(PositionPx.X, seg.Y);
            }
            else
            {
                IsGrounded = false;
                AttachedHwnd = 0;
                CurrentSegment = null;
            }

            return;
        }

        // Airborne semi-implicit Euler integration.
        double gravity = GravityPxPerSec2 * scale;
        double newVx = VelocityPxPerSec.X * Math.Max(0.0, 1.0 - (AirDrag * stepSec));
        double newVy = VelocityPxPerSec.Y + (gravity * stepSec);

        PxPoint clampedVel = ClampVelocity(new PxPoint(newVx, newVy), scale);
        newVx = clampedVel.X;
        newVy = clampedVel.Y;

        PxPoint prevPos = PositionPx;
        double candidateX = prevPos.X + (newVx * stepSec);
        double candidateY = prevPos.Y + (newVy * stepSec);

        // Horizontal virtual-desktop wall bounce.
        PxRect vBounds = map.VirtualBoundsPx;
        double halfWidth = (WidthPx * 0.5) * scale;
        double wallMinX = vBounds.Left + halfWidth;
        double wallMaxX = vBounds.Right - halfWidth;

        if (wallMinX <= wallMaxX)
        {
            if (candidateX < wallMinX)
            {
                candidateX = wallMinX;
                newVx = Math.Abs(newVx) * WallRestitution;
                HitWallThisStep = true;
            }
            else if (candidateX > wallMaxX)
            {
                candidateX = wallMaxX;
                newVx = -Math.Abs(newVx) * WallRestitution;
                HitWallThisStep = true;
            }
        }

        PxPoint nextPos = new(candidateX, candidateY);

        // Swept one-way top-edge landing while descending (prevents high-speed tunneling).
        if (newVy >= 0.0)
        {
            PxSegment? landed = map.FindLandingSegment(prevPos, nextPos);
            if (landed is { } seg)
            {
                HandleSurfaceImpact(seg, ref nextPos, ref newVx, ref newVy, scale);
                PositionPx = nextPos;
                VelocityPxPerSec = new PxPoint(newVx, newVy);
                return;
            }
        }

        // Screen bottom floor fallback so character can never fall below the monitor work area.
        double fallbackFloorY = map.GetFloorYAt(nextPos);
        if (newVy >= 0.0 && nextPos.Y >= fallbackFloorY)
        {
            var floorSeg = new PxSegment(
                Y: fallbackFloorY,
                X0: vBounds.Left,
                X1: vBounds.Right,
                Hwnd: 0,
                IsTaskbar: true,
                IsVisibleEdge: true);

            HandleSurfaceImpact(floorSeg, ref nextPos, ref newVx, ref newVy, scale);
        }

        PositionPx = nextPos;
        VelocityPxPerSec = new PxPoint(newVx, newVy);
    }

    private void HandleSurfaceImpact(
        PxSegment seg,
        ref PxPoint nextPos,
        ref double vx,
        ref double vy,
        double scale)
    {
        nextPos = new PxPoint(nextPos.X, seg.Y);
        LandedThisStep = true;

        // Thrown high-speed impact bounces once with restitution while clamped at/above seg.Y (zero tunneling).
        if (IsThrown && FloorRestitution > 0.0 && vy > 260.0 * scale)
        {
            vy = -vy * FloorRestitution;
            vx *= 0.8;
            IsGrounded = false;
            AttachedHwnd = 0;
            CurrentSegment = null;
            if (Math.Abs(vy) <= 260.0 * scale)
            {
                IsThrown = false;
            }

            return;
        }

        vy = 0.0;
        IsGrounded = true;
        IsThrown = false;
        AttachedHwnd = seg.Hwnd;
        CurrentSegment = seg;
    }

    private PxPoint ClampVelocity(PxPoint v, double scale)
    {
        double maxSpeed = MaxSpeedPxPerSec * Math.Max(0.5, scale);
        double speedSq = v.LengthSquared;
        if (speedSq <= maxSpeed * maxSpeed)
        {
            return v;
        }

        double speed = Math.Sqrt(speedSq);
        double factor = maxSpeed / speed;
        return new PxPoint(v.X * factor, v.Y * factor);
    }
}
