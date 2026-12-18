namespace DesktopCompanion.Core.Contracts;

/// <summary>
/// Immutable snapshot of a top-level desktop window in ScreenPx coordinates.
/// </summary>
public sealed record WindowSnapshot(
    nint Hwnd,
    int Pid,
    string ProcessName,
    string ClassName,
    string Title,
    PxRect BoundsPx,
    int ZOrder,
    bool IsMaximized,
    bool IsMinimized,
    bool IsFullscreen,
    PxPoint VelocityPxPerSec,
    double TimestampSec,
    PxRect? CaptionButtonsPx = null,
    nint MonitorHandle = 0,
    bool IsCloaked = false,
    bool IsTopmost = false);

/// <summary>
/// Immutable snapshot of all monitors and Z-ordered desktop windows at a point in time.
/// </summary>
public sealed record DesktopSnapshot(
    IReadOnlyList<MonitorInfo> Monitors,
    IReadOnlyList<WindowSnapshot> Windows,
    nint ForegroundHwnd,
    double TimestampSec)
{
    public static DesktopSnapshot Empty { get; } = new(
        Array.Empty<MonitorInfo>(),
        Array.Empty<WindowSnapshot>(),
        0,
        0.0);

    public WindowSnapshot? FindWindow(nint hwnd)
    {
        if (hwnd == 0)
        {
            return null;
        }

        for (int i = 0; i < Windows.Count; i++)
        {
            if (Windows[i].Hwnd == hwnd)
            {
                return Windows[i];
            }
        }

        return null;
    }

    public WindowSnapshot? ForegroundWindow => FindWindow(ForegroundHwnd);

    public MonitorInfo? FindMonitorAt(PxPoint pointPx)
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

        // Fall back to nearest monitor by squared distance to its clamped bounds.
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
}

/// <summary>
/// Tracks desktop monitors and top-level windows with optional high-frequency per-HWND watches.
/// </summary>
public interface IWindowTracker
{
    DesktopSnapshot Current { get; }

    event Action<DesktopSnapshot>? SnapshotUpdated;

    event Action<WindowSnapshot?>? ForegroundWindowChanged;

    void Watch(nint hwnd);

    void Unwatch(nint hwnd);
}
