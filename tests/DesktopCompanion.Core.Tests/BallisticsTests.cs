using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Core.Physics;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class BallisticsTests
{
    [Fact]
    public void TrySolveJumpArc_BetweenTwoLedges_ClosedFormAndSimulatedBodyLandOnTargetLedge()
    {
        var start = new PxPoint(300, 600);
        var target = new PxPoint(620, 460);
        const double gravity = CharacterBody.DefaultGravityPxPerSec2;

        bool solved = Ballistics.TrySolveJumpArc(start, target, gravity, out BallisticSolution sol);

        Assert.True(solved);
        Assert.True(sol.IsReachable);
        Assert.True(sol.LaunchVelocityPxPerSec.Y < 0.0); // launches upward
        Assert.True(sol.ApexYPx < Math.Min(start.Y, target.Y));

        // 1. Verify exact closed-form endpoint at FlightTimeSec.
        PxPoint exactEnd = Ballistics.EvaluatePosition(start, sol.LaunchVelocityPxPerSec, gravity, sol.FlightTimeSec);
        Assert.InRange(exactEnd.X, target.X - 0.5, target.X + 0.5);
        Assert.InRange(exactEnd.Y, target.Y - 0.5, target.Y + 0.5);

        // 2. Verify simulated CharacterBody actually lands on the target window ledge.
        var monitor = MonitorInfo.Create(1, @"\\.\DISPLAY1", new PxRect(0, 0, 1920, 1080), new PxRect(0, 0, 1920, 1040), 96, true);
        var targetWindow = new WindowSnapshot(
            Hwnd: 55,
            Pid: 10,
            ProcessName: "app",
            ClassName: "App",
            Title: "Target",
            BoundsPx: new PxRect(540, 460, 760, 760),
            ZOrder: 0,
            IsMaximized: false,
            IsMinimized: false,
            IsFullscreen: false,
            VelocityPxPerSec: PxPoint.Zero,
            TimestampSec: 0.0);
        var map = PlatformMap.Build(new DesktopSnapshot(new[] { monitor }, new[] { targetWindow }, 55, 0.0));

        var body = new CharacterBody(start) { AirDrag = 0.0 };
        body.Launch(sol.LaunchVelocityPxPerSec);

        double elapsed = 0.0;
        while (elapsed < sol.FlightTimeSec + 0.3 && !body.IsGrounded)
        {
            body.Step(1.0 / 120.0, map);
            elapsed += 1.0 / 120.0;
        }

        Assert.True(body.IsGrounded);
        Assert.Equal((nint)55, body.AttachedHwnd);
        Assert.Equal(460.0, body.PositionPx.Y, precision: 2);
        Assert.InRange(body.PositionPx.X, 540.0, 760.0);
    }

    [Fact]
    public void TrySolveJumpArc_DistantTargetExceedingSpeedLimit_ReturnsUnreachable()
    {
        var start = new PxPoint(100, 900);
        var farTarget = new PxPoint(2500, 100);

        bool solved = Ballistics.TrySolveJumpArc(start, farTarget, CharacterBody.DefaultGravityPxPerSec2, out BallisticSolution sol);

        Assert.False(solved);
        Assert.False(sol.IsReachable);
    }

    [Fact]
    public void SelectTravelStyle_ChoosesAppropriateStyleBasedOnReachabilityAndPreference()
    {
        const double g = CharacterBody.DefaultGravityPxPerSec2;

        // Same height, close -> Walk
        MoveStyle walkStyle = Ballistics.SelectTravelStyle(new PxPoint(200, 500), new PxPoint(350, 500), g, 1.0, prefersTeleport: true, out _);
        Assert.Equal(MoveStyle.Walk, walkStyle);

        // Reachable jump -> Jump
        MoveStyle jumpStyle = Ballistics.SelectTravelStyle(new PxPoint(200, 600), new PxPoint(450, 500), g, 1.0, prefersTeleport: true, out BallisticSolution sol);
        Assert.Equal(MoveStyle.Jump, jumpStyle);
        Assert.True(sol.IsReachable);

        // Out of jump range, DBZ character prefers Teleport
        MoveStyle dbzLong = Ballistics.SelectTravelStyle(new PxPoint(100, 900), new PxPoint(1000, 200), g, 1.0, prefersTeleport: true, out _);
        Assert.Equal(MoveStyle.Teleport, dbzLong);

        // Out of jump range, within ODM range, AoT character prefers OdmWireZip
        MoveStyle aotLong = Ballistics.SelectTravelStyle(new PxPoint(100, 900), new PxPoint(800, 300), g, 1.0, prefersTeleport: false, out _);
        Assert.Equal(MoveStyle.OdmWireZip, aotLong);
    }
}
