using DesktopCompanion.Core.Contracts;

namespace DesktopCompanion.Core.Physics;

/// <summary>
/// Solved parabolic jump trajectory between two ScreenPx coordinates.
/// </summary>
public readonly record struct BallisticSolution(
    bool IsReachable,
    PxPoint LaunchVelocityPxPerSec,
    double FlightTimeSec,
    double ApexYPx)
{
    public static BallisticSolution Unreachable => new(false, PxPoint.Zero, 0.0, 0.0);
}

/// <summary>
/// Parabolic jump arc solver and ODM grapple / teleport reachability helper in ScreenPx coordinates.
/// ScreenPx has Y increasing downward and positive gravity accelerating downward.
/// </summary>
public static class Ballistics
{
    public const double DefaultMaxJumpSpeedPxPerSec = 1350.0;
    public const double DefaultMaxOdmRangePx = 1100.0;
    public const double DefaultArcClearancePx = 64.0;

    /// <summary>
    /// Solves an exact ballistic launch velocity so that a projectile starting at <paramref name="startPx"/>
    /// rises above both endpoints by <paramref name="arcClearancePx"/> and descends onto <paramref name="targetPx"/>.
    /// </summary>
    public static bool TrySolveJumpArc(
        PxPoint startPx,
        PxPoint targetPx,
        double gravityPxPerSec2,
        out BallisticSolution solution,
        double scale = 1.0,
        double arcClearancePx = DefaultArcClearancePx,
        double maxLaunchSpeedPxPerSec = DefaultMaxJumpSpeedPxPerSec,
        double maxFlightTimeSec = 2.0)
    {
        double effectiveScale = scale > 0.0 ? scale : 1.0;
        double g = gravityPxPerSec2 * effectiveScale;
        if (g <= 1.0)
        {
            solution = BallisticSolution.Unreachable;
            return false;
        }

        double clearance = Math.Max(16.0, arcClearancePx) * effectiveScale;
        double apexY = Math.Min(startPx.Y, targetPx.Y) - clearance;

        double riseH = startPx.Y - apexY;
        double fallH = targetPx.Y - apexY;
        if (riseH <= 0.0 || fallH <= 0.0)
        {
            solution = BallisticSolution.Unreachable;
            return false;
        }

        double vy0 = -Math.Sqrt(2.0 * g * riseH);
        double tUp = Math.Sqrt((2.0 * riseH) / g);
        double tDown = Math.Sqrt((2.0 * fallH) / g);
        double totalTime = tUp + tDown;

        if (totalTime <= 1e-4 || totalTime > maxFlightTimeSec)
        {
            solution = BallisticSolution.Unreachable;
            return false;
        }

        double vx0 = (targetPx.X - startPx.X) / totalTime;
        var launchVel = new PxPoint(vx0, vy0);

        double maxSpeed = maxLaunchSpeedPxPerSec * effectiveScale;
        if (launchVel.Length > maxSpeed)
        {
            solution = BallisticSolution.Unreachable;
            return false;
        }

        solution = new BallisticSolution(true, launchVel, totalTime, apexY);
        return true;
    }

    /// <summary>
    /// Evaluates the closed-form ballistic position at elapsed time <paramref name="tSec"/>.
    /// </summary>
    public static PxPoint EvaluatePosition(
        PxPoint startPx,
        PxPoint launchVelocityPxPerSec,
        double gravityPxPerSec2,
        double tSec,
        double scale = 1.0)
    {
        double g = gravityPxPerSec2 * (scale > 0.0 ? scale : 1.0);
        double x = startPx.X + (launchVelocityPxPerSec.X * tSec);
        double y = startPx.Y + (launchVelocityPxPerSec.Y * tSec) + (0.5 * g * tSec * tSec);
        return new PxPoint(x, y);
    }

    /// <summary>
    /// Checks whether an AoT ODM grapple wire can reach <paramref name="targetPx"/> from <paramref name="originPx"/>.
    /// </summary>
    public static bool CanOdmGrapple(
        PxPoint originPx,
        PxPoint targetPx,
        double scale = 1.0,
        double maxRangePx = DefaultMaxOdmRangePx)
    {
        double effectiveScale = scale > 0.0 ? scale : 1.0;
        double dist = originPx.DistanceTo(targetPx);
        return dist >= 40.0 * effectiveScale && dist <= maxRangePx * effectiveScale;
    }

    /// <summary>
    /// Checks whether instant transmission / teleportation to <paramref name="targetPx"/> is valid within desktop bounds.
    /// </summary>
    public static bool CanTeleport(PxPoint targetPx, PxRect virtualBoundsPx) =>
        !virtualBoundsPx.IsEmpty && virtualBoundsPx.Contains(targetPx);

    /// <summary>
    /// Selects the most appropriate travel style between two points, outputting a jump solution when reachable.
    /// </summary>
    public static MoveStyle SelectTravelStyle(
        PxPoint fromPx,
        PxPoint toPx,
        double gravityPxPerSec2,
        double scale,
        bool prefersTeleport,
        out BallisticSolution jumpSolution)
    {
        double effectiveScale = scale > 0.0 ? scale : 1.0;

        if (Math.Abs(toPx.Y - fromPx.Y) <= 4.0 * effectiveScale &&
            Math.Abs(toPx.X - fromPx.X) <= 320.0 * effectiveScale)
        {
            jumpSolution = BallisticSolution.Unreachable;
            return MoveStyle.Walk;
        }

        if (TrySolveJumpArc(fromPx, toPx, gravityPxPerSec2, out jumpSolution, effectiveScale))
        {
            return MoveStyle.Jump;
        }

        if (prefersTeleport)
        {
            return MoveStyle.Teleport;
        }

        return CanOdmGrapple(fromPx, toPx, effectiveScale)
            ? MoveStyle.OdmWireZip
            : MoveStyle.Teleport;
    }
}
