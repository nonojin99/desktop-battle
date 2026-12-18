using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Core.Physics;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class SegmentMathTests
{
    private static MonitorInfo Primary1080p() =>
        MonitorInfo.Create(
            handle: 1,
            deviceName: @"\\.\DISPLAY1",
            boundsPx: new PxRect(0, 0, 1920, 1080),
            workAreaPx: new PxRect(0, 0, 1920, 1040),
            dpi: 96,
            isPrimary: true);

    private static WindowSnapshot MakeWindow(
        nint hwnd,
        PxRect bounds,
        int zOrder,
        bool isMaximized = false,
        bool isMinimized = false,
        bool isFullscreen = false,
        bool isCloaked = false,
        PxRect? captionButtons = null) =>
        new(
            Hwnd: hwnd,
            Pid: 1000 + (int)hwnd,
            ProcessName: "testapp",
            ClassName: "TestWindow",
            Title: $"Win{hwnd}",
            BoundsPx: bounds,
            ZOrder: zOrder,
            IsMaximized: isMaximized,
            IsMinimized: isMinimized,
            IsFullscreen: isFullscreen,
            VelocityPxPerSec: PxPoint.Zero,
            TimestampSec: 1.0,
            CaptionButtonsPx: captionButtons,
            MonitorHandle: 1,
            IsCloaked: isCloaked);

    [Fact]
    public void ExtractWalkableSegments_FrontWindowSplitsBackWindowTopEdge()
    {
        var monitors = new[] { Primary1080p() };
        var windows = new[]
        {
            MakeWindow(1, new PxRect(300, 150, 500, 400), zOrder: 0), // front occluder
            MakeWindow(2, new PxRect(100, 200, 700, 500), zOrder: 1)  // back window
        };

        IReadOnlyList<PxSegment> segments = SegmentMath.ExtractWalkableSegments(windows, monitors);

        // Front window has 1 unoccluded segment [300, 500] @ Y=150.
        Assert.Contains(segments, s => s.Hwnd == 1 && s.Y == 150 && s.X0 == 300 && s.X1 == 500);

        // Back window is split into [100, 300] and [500, 700] @ Y=200.
        var backSegments = segments.Where(s => s.Hwnd == 2).OrderBy(s => s.X0).ToList();
        Assert.Equal(2, backSegments.Count);
        Assert.Equal(200, backSegments[0].Y);
        Assert.Equal(100, backSegments[0].X0);
        Assert.Equal(300, backSegments[0].X1);
        Assert.Equal(500, backSegments[1].X0);
        Assert.Equal(700, backSegments[1].X1);
    }

    [Fact]
    public void ExtractWalkableSegments_FullOcclusionRemovesBackWindowEdge()
    {
        var monitors = new[] { Primary1080p() };
        var windows = new[]
        {
            MakeWindow(1, new PxRect(50, 100, 800, 600), zOrder: 0),  // fully covers back top edge
            MakeWindow(2, new PxRect(100, 200, 700, 500), zOrder: 1)
        };

        IReadOnlyList<PxSegment> segments = SegmentMath.ExtractWalkableSegments(windows, monitors);

        Assert.DoesNotContain(segments, s => s.Hwnd == 2);
        Assert.Single(segments, s => s.Hwnd == 1);
    }

    [Fact]
    public void ExtractWalkableSegments_MinimizedAndCloakedWindowsDoNotOcclude()
    {
        var monitors = new[] { Primary1080p() };
        var windows = new[]
        {
            MakeWindow(1, new PxRect(0, 0, 1920, 1040), zOrder: 0, isMinimized: true),
            MakeWindow(2, new PxRect(0, 0, 1920, 1040), zOrder: 1, isCloaked: true),
            MakeWindow(3, new PxRect(200, 300, 600, 700), zOrder: 2)
        };

        IReadOnlyList<PxSegment> segments = SegmentMath.ExtractWalkableSegments(windows, monitors);

        PxSegment seg = Assert.Single(segments);
        Assert.Equal((nint)3, seg.Hwnd);
        Assert.Equal(200, seg.X0);
        Assert.Equal(600, seg.X1);
        Assert.Equal(300, seg.Y);
    }

    [Fact]
    public void ExtractWalkableSegments_MaximizedFrontWindowOccludesBackButEmitsNoOwnLedge()
    {
        var monitors = new[] { Primary1080p() };
        var windows = new[]
        {
            MakeWindow(1, new PxRect(0, 0, 1920, 1040), zOrder: 0, isMaximized: true),
            MakeWindow(2, new PxRect(200, 300, 600, 700), zOrder: 1)
        };

        IReadOnlyList<PxSegment> segments = SegmentMath.ExtractWalkableSegments(windows, monitors);

        Assert.Empty(segments);
    }

    [Fact]
    public void ExtractWalkableSegments_MultiMonitorNegativeXCoordinatesPreservedAndClamped()
    {
        var leftMonitor = MonitorInfo.Create(
            handle: 2,
            deviceName: @"\\.\DISPLAY2",
            boundsPx: new PxRect(-1920, 0, 0, 1080),
            workAreaPx: new PxRect(-1920, 0, 0, 1040),
            dpi: 144,
            isPrimary: false);
        var primary = Primary1080p();
        var monitors = new[] { leftMonitor, primary };

        var windows = new[]
        {
            // Fully on left monitor (negative X), extending past left edge -1920.
            MakeWindow(10, new PxRect(-2000, 250, -1400, 600), zOrder: 0),
            // Spanning across monitor seam [-200, 300] at Y=400.
            MakeWindow(11, new PxRect(-200, 400, 300, 700), zOrder: 1)
        };

        IReadOnlyList<PxSegment> segments = SegmentMath.ExtractWalkableSegments(windows, monitors);

        PxSegment leftSeg = Assert.Single(segments, s => s.Hwnd == 10);
        Assert.Equal(-1920, leftSeg.X0);
        Assert.Equal(-1400, leftSeg.X1);
        Assert.Equal(250, leftSeg.Y);

        // Spanning window is seamlessly merged across the x=0 monitor boundary.
        PxSegment spanSeg = Assert.Single(segments, s => s.Hwnd == 11);
        Assert.Equal(-200, spanSeg.X0);
        Assert.Equal(300, spanSeg.X1);
        Assert.Equal(400, spanSeg.Y);
    }

    [Fact]
    public void ExtractWalkableSegments_PrunesSegmentsShorterThan24Px()
    {
        var monitors = new[] { Primary1080p() };
        var windows = new[]
        {
            // Leaves only 20px on left [100..120] (pruned) and 24px on right [500..524] (kept).
            MakeWindow(1, new PxRect(120, 100, 500, 400), zOrder: 0),
            MakeWindow(2, new PxRect(100, 200, 524, 500), zOrder: 1)
        };

        IReadOnlyList<PxSegment> segments = SegmentMath.ExtractWalkableSegments(windows, monitors);

        var backSegments = segments.Where(s => s.Hwnd == 2).ToList();
        PxSegment kept = Assert.Single(backSegments);
        Assert.Equal(500, kept.X0);
        Assert.Equal(524, kept.X1);
        Assert.Equal(24, kept.Length);
    }
}
