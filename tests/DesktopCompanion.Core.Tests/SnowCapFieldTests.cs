using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Core.Physics;
using DesktopCompanion.Core.Weather;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class SnowCapFieldTests
{
    private static readonly MonitorInfo PrimaryMonitor = MonitorInfo.Create(
        handle: (nint)1,
        deviceName: @"\\.\DISPLAY1",
        boundsPx: new PxRect(0, 0, 1920, 1080),
        workAreaPx: new PxRect(0, 0, 1920, 1040),
        dpi: 96,
        isPrimary: true);

    private static WeatherState ColdSnowWeather() =>
        WmoWeatherMapper.Map(75, temperatureC: -4.0, precipitationMmH: 2.0, windSpeedKmh: 10.0, snowfallCmH: 2.5);

    private static WeatherState WarmClearWeather() =>
        WmoWeatherMapper.Map(0, temperatureC: 18.0, precipitationMmH: 0.0, windSpeedKmh: 5.0);

    private static WindowSnapshot MakeWindow(nint hwnd, PxRect bounds, int zOrder = 0, bool minimized = false) =>
        new(
            Hwnd: hwnd,
            Pid: 1000,
            ProcessName: "notepad",
            ClassName: "Notepad",
            Title: "Test",
            BoundsPx: bounds,
            ZOrder: zOrder,
            IsMaximized: false,
            IsMinimized: minimized,
            IsFullscreen: false,
            VelocityPxPerSec: PxPoint.Zero,
            TimestampSec: 0.0);

    [Fact]
    public void Deposit_SmoothsNeighborsAndCapsAtMaxThicknessScaledByDpi()
    {
        var field = new SnowCapField();
        nint hwnd = (nint)101;
        double dpi = 1.5;
        var seg = new PxSegment(Y: 300, X0: 200, X1: 600, Hwnd: hwnd);

        // Repeatedly deposit at center x = 400.
        for (int i = 0; i < 80; i++)
        {
            Assert.True(field.Deposit(hwnd, 400.0, 2.0 * dpi, seg, dpi));
        }

        IReadOnlyList<SnowCapSpan> caps = field.GetWindowCaps();
        Assert.Single(caps);
        SnowCapSpan span = caps[0];
        Assert.Equal(hwnd, span.Hwnd);
        Assert.Equal(SnowCapField.BinWidthDip * dpi, span.BinWidthPx, precision: 4);

        float maxExpected = (float)(SnowCapField.MaxThicknessDip * dpi);
        Assert.All(span.HeightsPx, h => Assert.InRange(h, 0f, maxExpected + 0.001f));

        // Neighbor smoothing should distribute snow across multiple bins around the peak.
        int nonZeroBins = span.HeightsPx.Count(h => h > 0.5f);
        Assert.True(nonZeroBins >= 3, $"Expected smoothed snow across >= 3 bins, got {nonZeroBins}");
    }

    [Fact]
    public void Update_RapidWindowMoveAndShakeShedFallingSnowClumps()
    {
        var field = new SnowCapField();
        nint hwnd = (nint)202;
        WeatherState snow = ColdSnowWeather();

        var win0 = MakeWindow(hwnd, new PxRect(200, 300, 600, 600));
        PlatformMap map0 = PlatformMap.Build(new DesktopSnapshot(new[] { PrimaryMonitor }, new[] { win0 }, hwnd, 0.0));
        PxSegment seg0 = map0.GetSegmentsForWindow(hwnd)[0];

        for (double x = 220; x <= 580; x += 8)
        {
            field.Deposit(hwnd, x, 10.0, seg0, dpiScale: 1.0);
        }

        // Baseline update (stationary -> 0 clumps shed).
        IReadOnlyList<ShedSnowClump> stationaryClumps = field.Update(0.016, map0, snow, 0.016);
        Assert.Empty(stationaryClumps);
        Assert.True(field.TryGetWindowSnow(hwnd, out _, out double beforeTotal));

        // Rapid move by +60px in one 16ms frame (|dx| > 18px and speed > 450px/s).
        var win1 = MakeWindow(hwnd, new PxRect(260, 300, 660, 600));
        PlatformMap map1 = PlatformMap.Build(new DesktopSnapshot(new[] { PrimaryMonitor }, new[] { win1 }, hwnd, 0.032));
        IReadOnlyList<ShedSnowClump> shedOnRapid = field.Update(0.016, map1, snow, 0.032);

        Assert.NotEmpty(shedOnRapid);
        field.TryGetWindowSnow(hwnd, out _, out double afterRapidTotal);
        Assert.True(afterRapidTotal < beforeTotal, "Rapid move should reduce accumulated snow.");
    }

    [Fact]
    public void Update_OccludingWindowShedsCoveredBinsAndClipsRenderSpans()
    {
        var field = new SnowCapField();
        nint backHwnd = (nint)301;
        nint frontHwnd = (nint)302;
        WeatherState snow = ColdSnowWeather();

        var backWin = MakeWindow(backHwnd, new PxRect(200, 400, 800, 750), zOrder: 1);
        PlatformMap map0 = PlatformMap.Build(new DesktopSnapshot(new[] { PrimaryMonitor }, new[] { backWin }, backHwnd, 0.0));
        PxSegment seg0 = map0.GetSegmentsForWindow(backHwnd)[0];

        for (double x = 220; x <= 780; x += 8)
        {
            field.Deposit(backHwnd, x, 10.0, seg0, dpiScale: 1.0);
        }

        field.Update(0.016, map0, snow, 0.016);

        // Front window covers the right half [500..850] of backWin's top edge.
        var frontWin = MakeWindow(frontHwnd, new PxRect(500, 250, 850, 650), zOrder: 0);
        PlatformMap map1 = PlatformMap.Build(new DesktopSnapshot(new[] { PrimaryMonitor }, new[] { frontWin, backWin }, frontHwnd, 0.032));
        IReadOnlyList<ShedSnowClump> shedOnOcclude = field.Update(0.016, map1, snow, 0.032);

        Assert.NotEmpty(shedOnOcclude);
        IReadOnlyList<SnowCapSpan> spans = field.GetWindowCaps();
        Assert.Single(spans);
        Assert.True(spans[0].SegmentX1 <= 504.0, $"Expected visible span clipped at occluder X=500, got X1={spans[0].SegmentX1}");
    }

    [Fact]
    public void Update_MeltsWhenNotSnowingAndPrunesClosedOrEmptyWindows()
    {
        var field = new SnowCapField();
        nint hwnd = (nint)404;
        var win = MakeWindow(hwnd, new PxRect(300, 350, 600, 650));
        PlatformMap map = PlatformMap.Build(new DesktopSnapshot(new[] { PrimaryMonitor }, new[] { win }, hwnd, 0.0));
        PxSegment seg = map.GetSegmentsForWindow(hwnd)[0];

        field.Deposit(hwnd, 450, 3.0, seg, 1.0);
        Assert.True(field.TryGetWindowSnow(hwnd, out _, out double initial));

        WeatherState warm = WarmClearWeather();
        double t = 0.0;
        for (int i = 0; i < 400; i++)
        {
            t += 0.05;
            field.Update(0.05, map, warm, t);
        }

        Assert.Equal(0, field.ActiveWindowCount);
        Assert.Empty(field.GetRenderSpans());
        Assert.True(initial > 0.0);

        // Re-deposit and close window -> sheds all snow and prunes immediately.
        field.Deposit(hwnd, 450, 8.0, seg, 1.0);
        PlatformMap emptyMap = PlatformMap.Build(new DesktopSnapshot(new[] { PrimaryMonitor }, Array.Empty<WindowSnapshot>(), 0, t + 0.05));
        IReadOnlyList<ShedSnowClump> shedOnClose = field.Update(0.05, emptyMap, ColdSnowWeather(), t + 0.05);

        Assert.NotEmpty(shedOnClose);
        Assert.Equal(0, field.ActiveWindowCount);
    }
}
