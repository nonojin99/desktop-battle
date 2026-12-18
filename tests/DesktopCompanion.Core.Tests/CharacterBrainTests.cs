using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Core.Physics;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class CharacterBrainTests
{
    private static MonitorInfo Primary1080p() =>
        MonitorInfo.Create(1, @"\\.\DISPLAY1", new PxRect(0, 0, 1920, 1080), new PxRect(0, 0, 1920, 1040), 96, true);

    private static PlatformMap MapWithWindow(nint hwnd, double left, double top, double right, double bottom, double t = 0.0)
    {
        var win = new WindowSnapshot(
            Hwnd: hwnd,
            Pid: 123,
            ProcessName: "code",
            ClassName: "Chrome_WidgetWin_1",
            Title: "Editor",
            BoundsPx: new PxRect(left, top, right, bottom),
            ZOrder: 0,
            IsMaximized: false,
            IsMinimized: false,
            IsFullscreen: false,
            VelocityPxPerSec: PxPoint.Zero,
            TimestampSec: t);
        return PlatformMap.Build(new DesktopSnapshot(new[] { Primary1080p() }, new[] { win }, hwnd, t));
    }

    [Fact]
    public void DragAndThrow_TransitionsDraggedToThrownToIdleOnLanding()
    {
        double now = 0.0;
        var map = MapWithWindow(10, 200, 600, 1200, 900, now);
        var body = new CharacterBody(new PxPoint(500, 600)) { FloorRestitution = 0.0 };
        body.TeleportTo(new PxPoint(500, 600), map);
        var arbiter = new BehaviorArbiter(() => now);
        var brain = new CharacterBrain(body, arbiter, randomSeed: 7);

        brain.BeginDrag(new PxPoint(500, 500), now);
        BrainOutput dragOut = brain.Step(1.0 / 60.0, now, map);
        Assert.Equal(CharacterBrainState.Dragged, dragOut.State);
        Assert.Equal("drag", dragOut.AnimationKey);
        Assert.Equal(BehaviorPriority.UserDrag, arbiter.CurrentPriority);

        // Drag briskly right and slightly up over 40ms.
        for (int i = 1; i <= 4; i++)
        {
            now += 0.010;
            brain.UpdateDrag(new PxPoint(500 + (i * 15), 500 - (i * 6)), now);
        }

        PxPoint releaseVel = brain.EndDrag(now);
        Assert.True(releaseVel.Length > 200.0);
        Assert.Equal(CharacterBrainState.Thrown, brain.State);
        Assert.Null(arbiter.CurrentOwnerId); // UserDrag lease released

        BrainOutput thrownOut = brain.Step(1.0 / 60.0, now + 0.016, map);
        Assert.Equal(CharacterBrainState.Thrown, thrownOut.State);
        Assert.Equal("fall", thrownOut.AnimationKey);

        // Simulate until character lands cleanly back on a ledge or floor.
        for (int i = 0; i < 180 && brain.State != CharacterBrainState.Idle; i++)
        {
            now += 1.0 / 60.0;
            brain.Step(1.0 / 60.0, now, map);
        }

        Assert.Equal(CharacterBrainState.Idle, brain.State);
        Assert.True(body.IsGrounded);
    }

    [Fact]
    public void EdgeHangAndClimb_TransitionsFromHangToClimbToIdleOnTopLedge()
    {
        double now = 0.0;
        var map = MapWithWindow(20, 400, 400, 900, 800, now);
        var body = new CharacterBody(new PxPoint(400, 420));
        var arbiter = new BehaviorArbiter(() => now);
        var brain = new CharacterBrain(body, arbiter, randomSeed: 3);

        brain.TriggerEdgeHang(hwnd: 20, side: -1, hangPosPx: new PxPoint(400, 430), hangDurationSec: 0.3);
        BrainOutput hangOut = brain.Step(0.05, now + 0.05, map);
        Assert.Equal(CharacterBrainState.EdgeHang, hangOut.State);
        Assert.Equal("hang", hangOut.AnimationKey);

        // Advance past hang duration -> transitions into Climb, then onto Idle atop the window.
        bool sawClimb = false;
        for (int i = 0; i < 90; i++)
        {
            now += 0.02;
            BrainOutput stepOut = brain.Step(0.02, now, map);
            if (stepOut.State == CharacterBrainState.Climb)
            {
                sawClimb = true;
            }

            if (sawClimb && stepOut.State == CharacterBrainState.Idle)
            {
                break;
            }
        }

        Assert.True(sawClimb);
        Assert.Equal(CharacterBrainState.Idle, brain.State);
        Assert.True(body.IsGrounded);
        Assert.Equal((nint)20, body.AttachedHwnd);
        Assert.Equal(400.0, body.PositionPx.Y, precision: 2);
    }

    [Fact]
    public void WindowShakeWhileGrounded_TriggersThrownStateAndShockwaveVfx()
    {
        double now = 0.0;
        PlatformMap prevMap = MapWithWindow(30, 300, 500, 800, 850, now);
        var body = new CharacterBody(new PxPoint(550, 500));
        body.TeleportTo(new PxPoint(550, 500), prevMap);

        var arbiter = new BehaviorArbiter(() => now);
        var brain = new CharacterBrain(body, arbiter, randomSeed: 11);

        // Oscillate window left and right rapidly while character stands on it.
        double[] leftPositions = { 300, 370, 300, 370, 300 };
        bool shookOff = false;
        bool emittedShockwave = false;

        foreach (double left in leftPositions)
        {
            now += 0.07;
            PlatformMap currMap = MapWithWindow(30, left, 500, left + 500, 850, now);
            BrainOutput output = brain.Step(0.07, now, currMap, prevMap);
            prevMap = currMap;

            if (output.State == CharacterBrainState.Thrown)
            {
                shookOff = true;
            }

            if (output.VfxEvents.Any(v => v.Kind == VfxKind.Shockwave))
            {
                emittedShockwave = true;
            }
        }

        Assert.True(shookOff);
        Assert.True(emittedShockwave);
        Assert.False(body.IsGrounded);
        Assert.True(body.VelocityPxPerSec.Y < 0.0);
    }

    [Fact]
    public void RequestMoveTo_TeleportAndOdmWireZip_EmitExpectedVfxAndReachTarget()
    {
        double now = 0.0;
        var map = MapWithWindow(40, 200, 500, 1400, 900, now);
        var body = new CharacterBody(new PxPoint(300, 500));
        body.TeleportTo(new PxPoint(300, 500), map);
        var arbiter = new BehaviorArbiter(() => now);
        var brain = new CharacterBrain(body, arbiter, randomSeed: 5, prefersTeleport: true);

        // 1. Teleport emits TeleportBurst VFX and lands at target.
        var tpTarget = new PxPoint(1200, 500);
        brain.RequestMoveTo(tpTarget, MoveStyle.Teleport, CharacterIntent.Cheer);

        BrainOutput firstTick = brain.Step(0.05, now + 0.05, map);
        Assert.Equal(CharacterBrainState.TeleportZip, firstTick.State);
        Assert.Equal("charge", firstTick.AnimationKey);
        Assert.Contains(firstTick.VfxEvents, v => v.Kind == VfxKind.TeleportBurst);

        BrainOutput arriveTick = firstTick;
        for (int i = 0; i < 15 && brain.State == CharacterBrainState.TeleportZip; i++)
        {
            now += 0.05;
            arriveTick = brain.Step(0.05, now, map);
        }

        Assert.Equal(CharacterBrainState.Celebrate, arriveTick.State);
        Assert.Equal("cheer", arriveTick.AnimationKey);
        Assert.Equal(1200.0, body.PositionPx.X, precision: 2);
        Assert.Equal(500.0, body.PositionPx.Y, precision: 2);

        // 2. ODM Wire Zip emits OdmWireAnchor VFX and zips to target.
        var zipTarget = new PxPoint(350, 500);
        brain.RequestMoveTo(zipTarget, MoveStyle.OdmWireZip, CharacterIntent.Idle);

        BrainOutput zipTick = brain.Step(0.05, now + 0.05, map);
        Assert.Equal(CharacterBrainState.TeleportZip, zipTick.State);
        Assert.Equal("attack", zipTick.AnimationKey);
        Assert.Contains(zipTick.VfxEvents, v => v.Kind == VfxKind.OdmWireAnchor);
    }
}
