using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Core.Physics;
using DesktopCompanion.Core.Weather;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class WeatherParticleSimulationTests
{
    private static readonly MonitorInfo PrimaryMonitor = MonitorInfo.Create(
        handle: (nint)1,
        deviceName: @"\\.\DISPLAY1",
        boundsPx: new PxRect(0, 0, 1920, 1080),
        workAreaPx: new PxRect(0, 0, 1920, 1040),
        dpi: 96,
        isPrimary: true);

    private static readonly MonitorInfo NegativeLeftMonitor = MonitorInfo.Create(
        handle: (nint)2,
        deviceName: @"\\.\DISPLAY2",
        boundsPx: new PxRect(-1920, -200, 0, 880),
        workAreaPx: new PxRect(-1920, -200, 0, 840),
        dpi: 120, // 125% DPI
        isPrimary: false);

    private static WindowSnapshot MakeWindow(nint hwnd, PxRect bounds) =>
        new(
            Hwnd: hwnd,
            Pid: 2000,
            ProcessName: "code",
            ClassName: "Chrome_WidgetWin_1",
            Title: "Editor",
            BoundsPx: bounds,
            ZOrder: 0,
            IsMaximized: false,
            IsMinimized: false,
            IsFullscreen: false,
            VelocityPxPerSec: PxPoint.Zero,
            TimestampSec: 0.0);

    [Fact]
    public void Rain_CollidesWithWindowTopEdgeAndSpawnsUpwardSplashParticles()
    {
        nint hwnd = (nint)501;
        var win = MakeWindow(hwnd, new PxRect(100, 220, 1820, 760));
        PlatformMap map = PlatformMap.Build(new DesktopSnapshot(new[] { PrimaryMonitor }, new[] { win }, hwnd, 0.0));
        WeatherState rain = WeatherSimulator.CreateSimulatedState(WeatherSimMode.HeavyRain)!;

        var sim = new WeatherParticleSimulation(PrimaryMonitor, seed: 42);
        bool sawUpwardSplash = false;
        int totalCollisions = 0;

        for (int i = 0; i < 120; i++)
        {
            sim.Step(0.016, rain, map, densityScale: 1.0);
            totalCollisions += sim.CollisionsThisStep;

            ReadOnlySpan<SplashParticle> splashes = sim.SplashParticles;
            for (int s = 0; s < splashes.Length; s++)
            {
                if (splashes[s].Active && splashes[s].Vy < 0.0)
                {
                    sawUpwardSplash = true;
                }
            }

            Assert.InRange(sim.ActiveRainCount, 0, WeatherParticleSimulation.MaxRainDrops);
            Assert.InRange(sim.ActiveSplashCount, 0, WeatherParticleSimulation.MaxSplashParticles);
        }

        Assert.True(totalCollisions > 0, "Expected raindrops to collide with window top edge or taskbar.");
        Assert.True(sawUpwardSplash, "Expected raindrop collisions to spawn upward-arcing SplashParticles.");
    }

    [Fact]
    public void Snow_DepositsIntoSnowCapFieldOnNegativeSecondaryMonitorCoordinates()
    {
        nint hwnd = (nint)601;
        // Window located completely on negative-X secondary monitor.
        var win = MakeWindow(hwnd, new PxRect(-1700, 100, -200, 650));
        PlatformMap map = PlatformMap.Build(new DesktopSnapshot(new[] { NegativeLeftMonitor, PrimaryMonitor }, new[] { win }, hwnd, 0.0));
        WeatherState snow = WeatherSimulator.CreateSimulatedState(WeatherSimMode.Snow)!;

        var snowCaps = new SnowCapField();
        var sim = new WeatherParticleSimulation(NegativeLeftMonitor, seed: 77);

        for (int i = 0; i < 360; i++)
        {
            sim.Step(0.033, snow, map, snowCaps, densityScale: 1.25, snowAccumulationEnabled: true);
            Assert.InRange(sim.ActiveSnowCount, 0, WeatherParticleSimulation.MaxSnowFlakes);
        }

        Assert.True(snowCaps.TryGetWindowSnow(hwnd, out double maxH, out _), "Expected snowflakes to accumulate on negative-coordinate window.");
        Assert.True(maxH > 0.0);

        IReadOnlyList<SnowCapSpan> caps = snowCaps.GetWindowCaps();
        Assert.Single(caps);
        Assert.True(caps[0].SegmentX0 < 0.0 && caps[0].SegmentX1 < 0.0);
    }

    [Fact]
    public void ShedSnowClumps_FallUnderGravityAndDissolveOnLowerFloor()
    {
        PlatformMap map = PlatformMap.Build(new DesktopSnapshot(new[] { PrimaryMonitor }, Array.Empty<WindowSnapshot>(), 0, 0.0));
        WeatherState clear = WeatherState.ClearDefault;
        var sim = new WeatherParticleSimulation(PrimaryMonitor, seed: 99);

        var shed = new[]
        {
            new ShedSnowClump(XPx: 500, YPx: 300, VxPxPerSec: 30, VyPxPerSec: 20, RadiusPx: 4.0, Mass: 5.0),
            new ShedSnowClump(XPx: 540, YPx: 300, VxPxPerSec: -20, VyPxPerSec: 15, RadiusPx: 3.5, Mass: 4.0)
        };

        sim.AddShedClumps(shed);
        sim.Step(0.016, clear, map);
        Assert.Equal(2, sim.ActiveSnowClumpCount);

        double initialY = sim.SnowClumps[0].Y;
        sim.Step(0.05, clear, map);
        Assert.True(sim.SnowClumps[0].Y > initialY, "Shed clump should fall downward under gravity.");

        // Advance until clumps hit the taskbar floor (Y = 1040) and dissolve.
        for (int i = 0; i < 120; i++)
        {
            sim.Step(0.033, clear, map);
        }

        Assert.Equal(0, sim.ActiveSnowClumpCount);
    }

    [Fact]
    public void Thunderstorm_LightningFlashAlphaNeverExceedsWcagCapOf030()
    {
        PlatformMap map = PlatformMap.Build(new DesktopSnapshot(new[] { PrimaryMonitor }, Array.Empty<WindowSnapshot>(), 0, 0.0));
        WeatherState storm = WeatherSimulator.CreateSimulatedState(WeatherSimMode.Thunderstorm)!;
        var sim = new WeatherParticleSimulation(PrimaryMonitor, seed: 123);

        int triggers = 0;
        double peakAlpha = 0.0;

        // Simulate 40 seconds of storm at 0.05s steps.
        for (int i = 0; i < 800; i++)
        {
            sim.Step(0.05, storm, map, lightningEnabled: true, reduceFlashing: false);
            peakAlpha = Math.Max(peakAlpha, sim.LightningFlashAlpha);
            Assert.InRange(sim.LightningFlashAlpha, 0.0, WeatherParticleSimulation.MaxLightningFlashAlpha + 1e-9);
            if (sim.LightningTriggeredThisStep)
            {
                triggers++;
            }
        }

        Assert.True(triggers >= 1, "Expected at least one lightning flash over 40s of thunderstorm.");
        Assert.True(peakAlpha <= WeatherParticleSimulation.MaxLightningFlashAlpha + 1e-9);
    }

    [Fact]
    public void Step_ClampsDtRespectsDensityScaleAndAllocatesZeroHeapBytes()
    {
        nint hwnd = (nint)701;
        var win = MakeWindow(hwnd, new PxRect(300, 400, 1200, 800));
        PlatformMap map = PlatformMap.Build(new DesktopSnapshot(new[] { PrimaryMonitor }, new[] { win }, hwnd, 0.0));
        WeatherState rain = WeatherSimulator.CreateSimulatedState(WeatherSimMode.HeavyRain)!;

        var lowSim = new WeatherParticleSimulation(PrimaryMonitor, seed: 7);
        var highSim = new WeatherParticleSimulation(PrimaryMonitor, seed: 7);

        for (int i = 0; i < 60; i++)
        {
            // Pass huge dt = 5.0s; should be clamped <= 0.05s without instability.
            lowSim.Step(5.0, rain, map, densityScale: 0.25);
            highSim.Step(5.0, rain, map, densityScale: 1.5);
        }

        Assert.True(highSim.ActiveRainCount > lowSim.ActiveRainCount);
        Assert.InRange(highSim.ActiveRainCount, 1, WeatherParticleSimulation.MaxRainDrops);

        // Zero-allocation check on warmed-up rain step.
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            highSim.Step(0.016, rain, map, densityScale: 1.0);
        }
        long allocAfter = GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(0L, allocAfter - allocBefore);
    }
}
