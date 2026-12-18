using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Core.Physics;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class CharacterBodyTests
{
    private static MonitorInfo Primary1080p(int dpi = 96) =>
        MonitorInfo.Create(
            handle: 1,
            deviceName: @"\\.\DISPLAY1",
            boundsPx: new PxRect(0, 0, 1920, 1080),
            workAreaPx: new PxRect(0, 0, 1920, 1040),
            dpi: dpi,
            isPrimary: true);

    private static WindowSnapshot MakeWindow(nint hwnd, PxRect bounds, double timestampSec = 0.0, bool isMinimized = false) =>
        new(
            Hwnd: hwnd,
            Pid: 100,
            ProcessName: "notepad",
            ClassName: "Notepad",
            Title: "Notes",
            BoundsPx: bounds,
            ZOrder: 0,
            IsMaximized: false,
            IsMinimized: isMinimized,
            IsFullscreen: false,
            VelocityPxPerSec: PxPoint.Zero,
            TimestampSec: timestampSec);

    [Fact]
    public void Step_SweptLandingAt3000PxPerSec_LandsCleanlyWithZeroTunneling()
    {
        var window = MakeWindow(42, new PxRect(400, 500, 800, 800));
        var map = PlatformMap.Build(new DesktopSnapshot(new[] { Primary1080p() }, new[] { window }, 42, 0.0));

        // Start above the ledge at Y=460, falling at 3000 px/s.
        // At 60Hz (16.6ms) naive single-step would jump 50px to Y=510 and tunnel right through Y=500.
        var body = new CharacterBody(new PxPoint(600, 460))
        {
            VelocityPxPerSec = new PxPoint(0, 3000)
        };

        body.Step(1.0 / 60.0, map);

        Assert.True(body.IsGrounded);
        Assert.Equal(500.0, body.PositionPx.Y, precision: 4);
        Assert.Equal((nint)42, body.AttachedHwnd);
        Assert.Equal(0.0, body.VelocityPxPerSec.Y, precision: 4);
    }

    [Fact]
    public void Step_MovingWindowRiding_TracksWindowDeltaAccurately()
    {
        var monitors = new[] { Primary1080p() };
        var winT0 = MakeWindow(77, new PxRect(300, 400, 700, 700), timestampSec: 0.0);
        var mapT0 = PlatformMap.Build(new DesktopSnapshot(monitors, new[] { winT0 }, 77, 0.0));

        var body = new CharacterBody(new PxPoint(500, 395))
        {
            VelocityPxPerSec = new PxPoint(0, 200)
        };
        body.Step(0.1, mapT0);
        Assert.True(body.IsGrounded);
        Assert.Equal((nint)77, body.AttachedHwnd);
        Assert.Equal(400.0, body.PositionPx.Y, precision: 4);

        // Move window by (+80, -35) in next frame.
        var winT1 = MakeWindow(77, new PxRect(380, 365, 780, 665), timestampSec: 1.0 / 60.0);
        var mapT1 = PlatformMap.Build(new DesktopSnapshot(monitors, new[] { winT1 }, 77, 1.0 / 60.0));

        body.Step(1.0 / 60.0, mapT1, previousMap: mapT0);

        Assert.True(body.IsGrounded);
        Assert.Equal((nint)77, body.AttachedHwnd);
        Assert.Equal(580.0, body.PositionPx.X, precision: 3);
        Assert.Equal(365.0, body.PositionPx.Y, precision: 3);

        // Now minimize the window -> character must detach and begin falling.
        var winT2 = MakeWindow(77, new PxRect(380, 365, 780, 665), timestampSec: 2.0 / 60.0, isMinimized: true);
        var mapT2 = PlatformMap.Build(new DesktopSnapshot(monitors, new[] { winT2 }, 0, 2.0 / 60.0));

        body.Step(1.0 / 60.0, mapT2, previousMap: mapT1);

        Assert.False(body.IsGrounded);
        Assert.Equal((nint)0, body.AttachedHwnd);
        Assert.True(body.VelocityPxPerSec.Y > 0.0);
    }

    [Fact]
    public void Step_FloorFallback_CatchesFallingCharacterAtMonitorWorkAreaBottom()
    {
        var map = PlatformMap.Build(new DesktopSnapshot(new[] { Primary1080p() }, Array.Empty<WindowSnapshot>(), 0, 0.0));
        var body = new CharacterBody(new PxPoint(500, 900))
        {
            VelocityPxPerSec = new PxPoint(0, 1200)
        };

        for (int i = 0; i < 30; i++)
        {
            body.Step(1.0 / 60.0, map);
        }

        Assert.True(body.IsGrounded);
        Assert.Equal(1040.0, body.PositionPx.Y, precision: 4);
        Assert.Equal((nint)0, body.AttachedHwnd);
        Assert.True(body.CurrentSegment?.IsTaskbar);
    }

    [Fact]
    public void Step_WallAndThrowBounce_ReversesVelocityWithRestitutionWithoutTunneling()
    {
        var map = PlatformMap.Build(new DesktopSnapshot(new[] { Primary1080p() }, Array.Empty<WindowSnapshot>(), 0, 0.0));

        // 1. Horizontal wall bounce off right edge (1920 - halfWidth 32 = 1888).
        var body = new CharacterBody(new PxPoint(1860, 500))
        {
            WallRestitution = 0.5
        };
        body.Launch(new PxPoint(2400, 0), markAsThrown: false);
        body.Step(0.05, map);

        Assert.True(body.HitWallThisStep);
        Assert.True(body.PositionPx.X <= 1888.001);
        Assert.True(body.VelocityPxPerSec.X < 0.0);

        // 2. High-speed thrown impact bounces off floor while staying at/above Y=1040.
        var thrownBody = new CharacterBody(new PxPoint(500, 1000))
        {
            FloorRestitution = 0.4
        };
        thrownBody.ReleaseDrag(new PxPoint(200, 1800), scale: 1.0);
        thrownBody.Step(0.04, map);

        Assert.True(thrownBody.LandedThisStep);
        Assert.True(thrownBody.PositionPx.Y <= 1040.001);
        Assert.True(thrownBody.VelocityPxPerSec.Y < 0.0); // bounced upward
    }

    [Fact]
    public void Step_HighDpiMonitor_ScalesGravityAndMaxSpeedClamp()
    {
        var monitor150 = Primary1080p(dpi: 144); // Scale = 1.5
        var map = PlatformMap.Build(new DesktopSnapshot(new[] { monitor150 }, Array.Empty<WindowSnapshot>(), 0, 0.0));
        var body = new CharacterBody(new PxPoint(500, 100));

        // Launch way above max speed -> clamped to 3500 * 1.5 = 5250.
        body.Step(1.0 / 120.0, map); // updates MonitorScale to 1.5
        body.Launch(new PxPoint(10000, 0));

        Assert.Equal(1.5, body.MonitorScale, precision: 4);
        Assert.Equal(3500.0 * 1.5, body.VelocityPxPerSec.Length, precision: 2);
    }
}
