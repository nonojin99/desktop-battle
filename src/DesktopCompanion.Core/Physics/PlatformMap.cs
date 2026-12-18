using DesktopCompanion.Core.Contracts;

namespace DesktopCompanion.Core.Physics;

/// <summary>
/// Immutable spatial representation of walkable window ledges, taskbar floors,
/// monitor bounds, and window lookup state built from a <see cref="DesktopSnapshot"/>.
/// </summary>
public sealed class PlatformMap
{
    private const double LandingEpsilon = 0.5;

    private readonly Dictionary<nint, WindowSnapshot> _windowsByHwnd;
    private readonly List<PxSegment> _allWalkable;

    public IReadOnlyList<PxSegment> WindowLedges { get; }

    public IReadOnlyList<PxSegment> FloorSegments { get; }

    public IReadOnlyList<PxSegment> AllWalkableSegments => _allWalkable;

    public IReadOnlyList<MonitorInfo> Monitors { get; }

    public PxRect VirtualBoundsPx { get; }

    public IReadOnlyDictionary<nint, WindowSnapshot> WindowsByHwnd => _windowsByHwnd;

    public double TimestampSec { get; }

    private PlatformMap(
        IReadOnlyList<MonitorInfo> monitors,
        IReadOnlyList<PxSegment> windowLedges,
        IReadOnlyList<PxSegment> floorSegments,
        Dictionary<nint, WindowSnapshot> windowsByHwnd,
        PxRect virtualBoundsPx,
        double timestampSec)
    {
        Monitors = monitors;
        WindowLedges = windowLedges;
        FloorSegments = floorSegments;
        _windowsByHwnd = windowsByHwnd;
        VirtualBoundsPx = virtualBoundsPx;
        TimestampSec = timestampSec;

        _allWalkable = new List<PxSegment>(windowLedges.Count + floorSegments.Count);
        _allWalkable.AddRange(windowLedges);
        _allWalkable.AddRange(floorSegments);
    }

    public static PlatformMap Build(
        DesktopSnapshot snapshot,
        double minSegmentLengthPx = SegmentMath.DefaultMinSegmentLengthPx,
        double headroomPx = 0.0,
        bool avoidCaptionButtons = false)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        IReadOnlyList<MonitorInfo> monitors = snapshot.Monitors;
        IReadOnlyList<PxSegment> ledges = SegmentMath.ExtractWalkableSegments(
            snapshot.Windows,
            monitors.Count > 0 ? monitors : null,
            minSegmentLengthPx,
            headroomPx,
            avoidCaptionButtons);

        var floors = new List<PxSegment>(monitors.Count);
        double minX = double.PositiveInfinity;
        double minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity;
        double maxY = double.NegativeInfinity;

        for (int i = 0; i < monitors.Count; i++)
        {
            MonitorInfo m = monitors[i];
            PxRect work = m.WorkAreaPx.IsEmpty ? m.BoundsPx : m.WorkAreaPx;
            if (!work.IsEmpty)
            {
                floors.Add(new PxSegment(
                    Y: work.Bottom,
                    X0: work.Left,
                    X1: work.Right,
                    Hwnd: 0,
                    IsTaskbar: true,
                    IsVisibleEdge: true));
            }

            PxRect b = m.BoundsPx;
            if (!b.IsEmpty)
            {
                minX = Math.Min(minX, b.Left);
                minY = Math.Min(minY, b.Top);
                maxX = Math.Max(maxX, b.Right);
                maxY = Math.Max(maxY, b.Bottom);
            }
        }

        PxRect virtualBounds = double.IsFinite(minX)
            ? new PxRect(minX, minY, maxX, maxY)
            : new PxRect(0, 0, 1920, 1080);

        var windowsByHwnd = new Dictionary<nint, WindowSnapshot>(snapshot.Windows.Count);
        for (int i = 0; i < snapshot.Windows.Count; i++)
        {
            WindowSnapshot w = snapshot.Windows[i];
            windowsByHwnd[w.Hwnd] = w;
        }

        return new PlatformMap(monitors, ledges, floors, windowsByHwnd, virtualBounds, snapshot.TimestampSec);
    }

    /// <summary>
    /// Swept one-way top-edge landing query from <paramref name="prevFeet"/> to <paramref name="nextFeet"/>.
    /// Computes the exact horizontal crossing point at each candidate segment's Y to prevent tunneling.
    /// </summary>
    public PxSegment? FindLandingSegment(PxPoint prevFeet, PxPoint nextFeet, double horizontalMarginPx = 0.0)
    {
        if (nextFeet.Y < prevFeet.Y - LandingEpsilon)
        {
            return null;
        }

        PxSegment? best = null;
        double bestT = double.PositiveInfinity;
        double dy = nextFeet.Y - prevFeet.Y;

        for (int i = 0; i < _allWalkable.Count; i++)
        {
            PxSegment seg = _allWalkable[i];
            if (seg.Y < prevFeet.Y - LandingEpsilon || seg.Y > nextFeet.Y + LandingEpsilon)
            {
                continue;
            }

            double t = dy > 1e-9 ? Math.Clamp((seg.Y - prevFeet.Y) / dy, 0.0, 1.0) : 1.0;
            double crossX = prevFeet.X + ((nextFeet.X - prevFeet.X) * t);

            if (!seg.ContainsX(crossX, horizontalMarginPx))
            {
                continue;
            }

            if (t < bestT || (Math.Abs(t - bestT) <= 1e-6 && best is not null && seg.Y < best.Value.Y))
            {
                bestT = t;
                best = seg;
            }
        }

        return best;
    }

    /// <summary>
    /// Finds a walkable segment currently supporting feet at (<paramref name="x"/>, <paramref name="feetY"/>).
    /// </summary>
    public PxSegment? FindSupportingSegment(
        double x,
        double feetY,
        nint preferredHwnd = 0,
        double verticalTolerancePx = 3.0)
    {
        PxSegment? fallback = null;

        for (int i = 0; i < _allWalkable.Count; i++)
        {
            PxSegment seg = _allWalkable[i];
            if (Math.Abs(seg.Y - feetY) > verticalTolerancePx || !seg.ContainsX(x))
            {
                continue;
            }

            if (preferredHwnd != 0 && seg.Hwnd == preferredHwnd)
            {
                return seg;
            }

            fallback ??= seg;
        }

        return fallback;
    }

    /// <summary>
    /// Finds the nearest walkable ledge (window top or taskbar floor) to <paramref name="fromPx"/>.
    /// </summary>
    public PxSegment? FindNearestLedge(
        PxPoint fromPx,
        double maxDistancePx = double.PositiveInfinity,
        nint excludeHwnd = 0,
        bool includeFloors = true)
    {
        IReadOnlyList<PxSegment> candidates = includeFloors ? _allWalkable : WindowLedges;
        PxSegment? best = null;
        double bestDistSq = double.IsFinite(maxDistancePx) ? maxDistancePx * maxDistancePx : double.PositiveInfinity;

        for (int i = 0; i < candidates.Count; i++)
        {
            PxSegment seg = candidates[i];
            if (excludeHwnd != 0 && seg.Hwnd == excludeHwnd)
            {
                continue;
            }

            double clampedX = Math.Clamp(fromPx.X, seg.X0, seg.X1);
            double dx = clampedX - fromPx.X;
            double dy = seg.Y - fromPx.Y;
            double distSq = (dx * dx) + (dy * dy);

            if (distSq < bestDistSq)
            {
                bestDistSq = distSq;
                best = seg;
            }
        }

        return best;
    }

    public IReadOnlyList<PxSegment> GetSegmentsForWindow(nint hwnd)
    {
        if (hwnd == 0)
        {
            return Array.Empty<PxSegment>();
        }

        var list = new List<PxSegment>(2);
        for (int i = 0; i < WindowLedges.Count; i++)
        {
            if (WindowLedges[i].Hwnd == hwnd)
            {
                list.Add(WindowLedges[i]);
            }
        }

        return list;
    }

    public MonitorInfo? GetMonitorAt(PxPoint pointPx)
    {
        if (Monitors.Count == 0)
        {
            return null;
        }

        for (int i = 0; i < Monitors.Count; i++)
        {
            if (Monitors[i].BoundsPx.Contains(pointPx))
            {
                return Monitors[i];
            }
        }

        MonitorInfo nearest = Monitors[0];
        double bestDistSq = double.PositiveInfinity;
        for (int i = 0; i < Monitors.Count; i++)
        {
            PxRect r = Monitors[i].BoundsPx;
            double cx = Math.Clamp(pointPx.X, r.Left, r.Right);
            double cy = Math.Clamp(pointPx.Y, r.Top, r.Bottom);
            double dx = pointPx.X - cx;
            double dy = pointPx.Y - cy;
            double distSq = (dx * dx) + (dy * dy);
            if (distSq < bestDistSq)
            {
                bestDistSq = distSq;
                nearest = Monitors[i];
            }
        }

        return nearest;
    }

    public double GetDpiScaleAt(PxPoint pointPx)
    {
        MonitorInfo? m = GetMonitorAt(pointPx);
        return m is not null && m.Scale > 0.0 ? m.Scale : 1.0;
    }

    public double GetFloorYAt(PxPoint pointPx)
    {
        MonitorInfo? m = GetMonitorAt(pointPx);
        if (m is null)
        {
            return VirtualBoundsPx.Bottom;
        }

        return m.WorkAreaPx.IsEmpty ? m.BoundsPx.Bottom : m.WorkAreaPx.Bottom;
    }

    /// <summary>
    /// Computes position and resize deltas for an attached window between two snapshots.
    /// </summary>
    public static bool TryGetWindowDelta(
        PlatformMap previous,
        PlatformMap current,
        nint hwnd,
        out PxPoint topLeftDeltaPx,
        out double widthDeltaPx,
        out WindowSnapshot? currentWindow)
    {
        topLeftDeltaPx = PxPoint.Zero;
        widthDeltaPx = 0.0;
        currentWindow = null;

        if (hwnd == 0)
        {
            return false;
        }

        if (!previous._windowsByHwnd.TryGetValue(hwnd, out WindowSnapshot? prevWin) ||
            !current._windowsByHwnd.TryGetValue(hwnd, out WindowSnapshot? currWin))
        {
            return false;
        }

        currentWindow = currWin;
        topLeftDeltaPx = new PxPoint(
            currWin.BoundsPx.Left - prevWin.BoundsPx.Left,
            currWin.BoundsPx.Top - prevWin.BoundsPx.Top);
        widthDeltaPx = currWin.BoundsPx.Width - prevWin.BoundsPx.Width;
        return true;
    }
}
