using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Win32;

namespace DesktopCompanion.Shell;

/// <summary>
/// Tracks Z-ordered top-level desktop windows in canonical ScreenPx coordinates.
/// Filters own-PID, invisible, minimized, DWM-cloaked, tool, transparent overlay,
/// and shell windows; computes window velocities and supports high-frequency HWND watches.
/// </summary>
internal sealed class WindowTracker : IWindowTracker, IDisposable
{
    private const double FullRefreshIntervalSec = 0.12;
    private const double MinWindowWidthPx = 160.0;
    private const double MinWindowHeightPx = 120.0;

    private static readonly HashSet<string> DeniedClassNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Windows.UI.Core.CoreWindow",
        "XamlExplorerHostIslandWindow",
        "TopLevelWindowForOverflowXamlIsland",
        "NotifyIconOverflowWindow",
        "Shell_InputSwitchTopLevelWindow",
        "TaskListThumbnailWnd",
        "EdgeUiInputTopWndClass",
        "MultitaskingViewFrame",
        "ForegroundStaging"
    };

    private readonly DisplayManager _displayManager;
    private readonly WinEventHookThread _hookThread;
    private readonly IUiDispatcher _ui;
    private readonly Func<double> _clockSec;
    private readonly uint _ownPid;

    private readonly Dictionary<uint, string> _pidNameCache = new(64);
    private readonly Dictionary<nint, string> _titleCache = new(128);
    private readonly Dictionary<nint, (PxRect Bounds, double TimestampSec)> _prevBounds = new(128);
    private readonly Dictionary<nint, int> _watchRefCounts = new(8);
    private readonly List<WinEventRecord> _eventScratch = new(64);

    private DesktopSnapshot _current = DesktopSnapshot.Empty;
    private nint _lastForegroundHwnd;
    private double _lastFullRefreshSec = -10.0;
    private bool _dirty = true;
    private bool _disposed;

    public DesktopSnapshot Current => _current;

    public event Action<DesktopSnapshot>? SnapshotUpdated;

    public event Action<WindowSnapshot?>? ForegroundWindowChanged;

    public WindowTracker(
        DisplayManager displayManager,
        WinEventHookThread hookThread,
        IUiDispatcher ui,
        Func<double> clockSec)
    {
        _displayManager = displayManager ?? throw new ArgumentNullException(nameof(displayManager));
        _hookThread = hookThread ?? throw new ArgumentNullException(nameof(hookThread));
        _ui = ui ?? throw new ArgumentNullException(nameof(ui));
        _clockSec = clockSec ?? throw new ArgumentNullException(nameof(clockSec));
        _ownPid = Kernel32.GetCurrentProcessId();

        _hookThread.ForegroundSignal += OnForegroundSignal;
        _displayManager.MonitorsChanged += OnMonitorsChanged;
    }

    public void Watch(nint hwnd)
    {
        if (hwnd == 0)
        {
            return;
        }

        _watchRefCounts.TryGetValue(hwnd, out int count);
        _watchRefCounts[hwnd] = count + 1;
    }

    public void Unwatch(nint hwnd)
    {
        if (hwnd == 0)
        {
            return;
        }

        if (_watchRefCounts.TryGetValue(hwnd, out int count))
        {
            if (count <= 1)
            {
                _watchRefCounts.Remove(hwnd);
            }
            else
            {
                _watchRefCounts[hwnd] = count - 1;
            }
        }
    }

    public void ForceRefresh(double timestampSec)
    {
        _dirty = true;
        RefreshFullSnapshot(timestampSec);
    }

    public void Tick(double timestampSec)
    {
        if (_disposed)
        {
            return;
        }

        bool sawForegroundEvent = false;
        bool sawStructureEvent = false;

        if (_hookThread.HasPendingEvents)
        {
            int count = _hookThread.DrainEvents(_eventScratch);
            for (int i = 0; i < count; i++)
            {
                WinEventRecord ev = _eventScratch[i];
                switch (ev.EventType)
                {
                    case NativeConstants.EVENT_SYSTEM_FOREGROUND:
                        sawForegroundEvent = true;
                        sawStructureEvent = true;
                        break;

                    case NativeConstants.EVENT_OBJECT_NAMECHANGE:
                        if (ev.Hwnd != 0)
                        {
                            _titleCache.Remove(ev.Hwnd);
                        }
                        break;

                    case NativeConstants.EVENT_OBJECT_DESTROY:
                        if (ev.Hwnd != 0)
                        {
                            _titleCache.Remove(ev.Hwnd);
                            _prevBounds.Remove(ev.Hwnd);
                        }
                        sawStructureEvent = true;
                        break;

                    case NativeConstants.EVENT_SYSTEM_MOVESIZEEND:
                    case NativeConstants.EVENT_SYSTEM_MINIMIZESTART:
                    case NativeConstants.EVENT_SYSTEM_MINIMIZEEND:
                        sawStructureEvent = true;
                        break;

                    case NativeConstants.EVENT_OBJECT_LOCATIONCHANGE:
                        if (_watchRefCounts.ContainsKey(ev.Hwnd))
                        {
                            // Watched window moved; will refresh below.
                        }
                        else
                        {
                            _dirty = true;
                        }
                        break;
                }
            }
        }

        if (sawStructureEvent)
        {
            _dirty = true;
        }

        bool fullDue = _dirty && (timestampSec - _lastFullRefreshSec >= FullRefreshIntervalSec || sawForegroundEvent);
        if (fullDue || _lastFullRefreshSec < 0.0)
        {
            RefreshFullSnapshot(timestampSec);
        }
        else if (_watchRefCounts.Count > 0)
        {
            RefreshWatchedWindowsOnly(timestampSec);
        }
    }

    public WindowSnapshot? QueryForegroundSnapshot(double timestampSec)
    {
        nint fg = User32.GetForegroundWindow();
        if (fg == 0)
        {
            return null;
        }

        WindowSnapshot? existing = _current.FindWindow(fg);
        if (existing is not null)
        {
            return existing;
        }

        // Build lightweight foreground snapshot even if excluded from walkable ledges (e.g. game or PPT slide show).
        User32.GetWindowThreadProcessId(fg, out uint pid);
        if (pid == _ownPid)
        {
            return null;
        }

        string procName = GetProcessNameCached(pid);
        string className = User32.GetClassNameString(fg);
        string title = GetTitleCached(fg);
        PxRect bounds = GetWindowBoundsPx(fg);
        nint hMon = User32.MonitorFromWindow(fg, NativeConstants.MONITOR_DEFAULTTONEAREST);
        MonitorInfo? mon = _displayManager.FindByHandle(hMon) ?? _displayManager.GetMonitorAt(bounds.Center);
        bool isFullscreen = mon is not null && CoversMonitor(bounds, mon.BoundsPx) && !DeniedClassNames.Contains(className);

        return new WindowSnapshot(
            Hwnd: fg,
            Pid: (int)pid,
            ProcessName: procName,
            ClassName: className,
            Title: title,
            BoundsPx: bounds,
            ZOrder: 0,
            IsMaximized: User32.IsZoomed(fg),
            IsMinimized: User32.IsIconic(fg),
            IsFullscreen: isFullscreen,
            VelocityPxPerSec: PxPoint.Zero,
            TimestampSec: timestampSec,
            CaptionButtonsPx: null,
            MonitorHandle: mon?.Handle ?? hMon,
            IsCloaked: Dwmapi.IsWindowCloaked(fg),
            IsTopmost: (User32.GetWindowLongPtr(fg, NativeConstants.GWL_EXSTYLE).ToInt64() & NativeConstants.WS_EX_TOPMOST) != 0);
    }

    private void OnForegroundSignal()
    {
        if (_disposed)
        {
            return;
        }

        _ui.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            _dirty = true;
            RefreshFullSnapshot(_clockSec());
        });
    }

    private void OnMonitorsChanged(IReadOnlyList<MonitorInfo> _)
    {
        _dirty = true;
    }

    private void RefreshFullSnapshot(double timestampSec)
    {
        _dirty = false;
        _lastFullRefreshSec = timestampSec;

        IReadOnlyList<MonitorInfo> monitors = _displayManager.Monitors.ToArray();
        nint fgHwnd = User32.GetForegroundWindow();
        var windows = new List<WindowSnapshot>(48);
        var seenHwnds = new HashSet<nint>();
        int zOrder = 0;

        User32.EnumWindows((nint hwnd, nint _) =>
        {
            if (!TryInspectWindow(hwnd, zOrder, timestampSec, monitors, out WindowSnapshot? snap) || snap is null)
            {
                return true;
            }

            windows.Add(snap);
            seenHwnds.Add(hwnd);
            zOrder++;
            return true;
        }, 0);

        // Prune stale bounds entries for destroyed/hidden windows.
        if (_prevBounds.Count > seenHwnds.Count + 32)
        {
            var stale = new List<nint>();
            foreach (nint k in _prevBounds.Keys)
            {
                if (!seenHwnds.Contains(k))
                {
                    stale.Add(k);
                }
            }

            for (int i = 0; i < stale.Count; i++)
            {
                _prevBounds.Remove(stale[i]);
                _titleCache.Remove(stale[i]);
            }
        }

        var snapshot = new DesktopSnapshot(monitors, windows, fgHwnd, timestampSec);
        _current = snapshot;
        SnapshotUpdated?.Invoke(snapshot);

        if (fgHwnd != _lastForegroundHwnd)
        {
            _lastForegroundHwnd = fgHwnd;
            WindowSnapshot? fgSnap = snapshot.FindWindow(fgHwnd) ?? QueryForegroundSnapshot(timestampSec);
            ForegroundWindowChanged?.Invoke(fgSnap);
        }
    }

    private void RefreshWatchedWindowsOnly(double timestampSec)
    {
        if (_current.Windows.Count == 0)
        {
            return;
        }

        bool anyChanged = false;
        WindowSnapshot[]? updated = null;

        for (int i = 0; i < _current.Windows.Count; i++)
        {
            WindowSnapshot win = _current.Windows[i];
            if (!_watchRefCounts.ContainsKey(win.Hwnd))
            {
                continue;
            }

            if (!User32.IsWindow(win.Hwnd) || !User32.IsWindowVisible(win.Hwnd) || User32.IsIconic(win.Hwnd) || Dwmapi.IsWindowCloaked(win.Hwnd))
            {
                // Window vanished or minimized: trigger a full refresh right away.
                RefreshFullSnapshot(timestampSec);
                return;
            }

            PxRect nextBounds = GetWindowBoundsPx(win.Hwnd);
            if (nextBounds != win.BoundsPx)
            {
                PxPoint velocity = ComputeVelocity(win.Hwnd, nextBounds, timestampSec);
                _prevBounds[win.Hwnd] = (nextBounds, timestampSec);

                updated ??= _current.Windows.ToArray();
                updated[i] = win with
                {
                    BoundsPx = nextBounds,
                    VelocityPxPerSec = velocity,
                    TimestampSec = timestampSec
                };
                anyChanged = true;
            }
        }

        if (anyChanged && updated is not null)
        {
            var snapshot = new DesktopSnapshot(_current.Monitors, updated, _current.ForegroundHwnd, timestampSec);
            _current = snapshot;
            SnapshotUpdated?.Invoke(snapshot);
        }
    }

    private bool TryInspectWindow(
        nint hwnd,
        int zOrder,
        double timestampSec,
        IReadOnlyList<MonitorInfo> monitors,
        out WindowSnapshot? snapshot)
    {
        snapshot = null;

        if (!User32.IsWindowVisible(hwnd) || User32.IsIconic(hwnd))
        {
            return false;
        }

        User32.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0 || pid == _ownPid)
        {
            return false;
        }

        long exStyle = User32.GetWindowLongPtr(hwnd, NativeConstants.GWL_EXSTYLE).ToInt64();
        if ((exStyle & NativeConstants.WS_EX_TOOLWINDOW) != 0)
        {
            return false;
        }

        // Ignore transparent click-through overlays belonging to other apps (Discord, NVIDIA, etc.).
        if ((exStyle & (NativeConstants.WS_EX_TRANSPARENT | NativeConstants.WS_EX_LAYERED)) ==
            (NativeConstants.WS_EX_TRANSPARENT | NativeConstants.WS_EX_LAYERED))
        {
            return false;
        }

        // Ignore captionless owned popups.
        long style = User32.GetWindowLongPtr(hwnd, NativeConstants.GWL_STYLE).ToInt64();
        if (User32.GetWindow(hwnd, NativeConstants.GW_OWNER) != 0 && (style & NativeConstants.WS_CAPTION) == 0)
        {
            return false;
        }

        if (Dwmapi.IsWindowCloaked(hwnd))
        {
            return false;
        }

        string className = User32.GetClassNameString(hwnd);
        if (string.IsNullOrEmpty(className) || DeniedClassNames.Contains(className))
        {
            return false;
        }

        PxRect bounds = GetWindowBoundsPx(hwnd);
        if (bounds.Width < MinWindowWidthPx || bounds.Height < MinWindowHeightPx)
        {
            return false;
        }

        string procName = GetProcessNameCached(pid);
        string title = GetTitleCached(hwnd);

        nint hMon = User32.MonitorFromWindow(hwnd, NativeConstants.MONITOR_DEFAULTTONEAREST);
        MonitorInfo? mon = FindMonitor(monitors, hMon, bounds.Center);
        bool isMaximized = User32.IsZoomed(hwnd);
        bool isFullscreen = mon is not null && CoversMonitor(bounds, mon.BoundsPx);
        bool isTopmost = (exStyle & NativeConstants.WS_EX_TOPMOST) != 0;

        PxRect? captionButtonsPx = null;
        if (Dwmapi.TryGetCaptionButtonBounds(hwnd, out RECT capRect))
        {
            // DWMWA_CAPTION_BUTTON_BOUNDS is window-relative; translate to ScreenPx.
            captionButtonsPx = new PxRect(
                bounds.Left + capRect.Left,
                bounds.Top + capRect.Top,
                bounds.Left + capRect.Right,
                bounds.Top + capRect.Bottom);
        }

        PxPoint velocity = ComputeVelocity(hwnd, bounds, timestampSec);
        _prevBounds[hwnd] = (bounds, timestampSec);

        snapshot = new WindowSnapshot(
            Hwnd: hwnd,
            Pid: (int)pid,
            ProcessName: procName,
            ClassName: className,
            Title: title,
            BoundsPx: bounds,
            ZOrder: zOrder,
            IsMaximized: isMaximized,
            IsMinimized: false,
            IsFullscreen: isFullscreen,
            VelocityPxPerSec: velocity,
            TimestampSec: timestampSec,
            CaptionButtonsPx: captionButtonsPx,
            MonitorHandle: mon?.Handle ?? hMon,
            IsCloaked: false,
            IsTopmost: isTopmost);

        return true;
    }

    private PxPoint ComputeVelocity(nint hwnd, PxRect currBounds, double timestampSec)
    {
        if (_prevBounds.TryGetValue(hwnd, out (PxRect Bounds, double TimestampSec) prev))
        {
            double dt = timestampSec - prev.TimestampSec;
            if (dt > 0.001 && dt < 1.0)
            {
                return new PxPoint(
                    (currBounds.Left - prev.Bounds.Left) / dt,
                    (currBounds.Top - prev.Bounds.Top) / dt);
            }
        }

        return PxPoint.Zero;
    }

    private static PxRect GetWindowBoundsPx(nint hwnd)
    {
        if (Dwmapi.TryGetExtendedFrameBounds(hwnd, out RECT dwmRect))
        {
            return new PxRect(dwmRect.Left, dwmRect.Top, dwmRect.Right, dwmRect.Bottom);
        }

        if (User32.GetWindowRect(hwnd, out RECT winRect))
        {
            return new PxRect(winRect.Left, winRect.Top, winRect.Right, winRect.Bottom);
        }

        return PxRect.Empty;
    }

    private string GetProcessNameCached(uint pid)
    {
        if (_pidNameCache.TryGetValue(pid, out string? name))
        {
            return name;
        }

        name = Kernel32.TryGetProcessNameLower(pid);
        if (_pidNameCache.Count > 256)
        {
            _pidNameCache.Clear();
        }

        _pidNameCache[pid] = name;
        return name;
    }

    private string GetTitleCached(nint hwnd)
    {
        if (_titleCache.TryGetValue(hwnd, out string? title))
        {
            return title;
        }

        title = User32.GetWindowTextString(hwnd);
        _titleCache[hwnd] = title;
        return title;
    }

    private static MonitorInfo? FindMonitor(IReadOnlyList<MonitorInfo> monitors, nint handle, PxPoint fallbackPt)
    {
        for (int i = 0; i < monitors.Count; i++)
        {
            if (monitors[i].Handle == handle)
            {
                return monitors[i];
            }
        }

        for (int i = 0; i < monitors.Count; i++)
        {
            if (monitors[i].BoundsPx.Contains(fallbackPt))
            {
                return monitors[i];
            }
        }

        return monitors.Count > 0 ? monitors[0] : null;
    }

    internal static bool CoversMonitor(PxRect windowBounds, PxRect monitorBounds)
    {
        const double tol = 2.0;
        return windowBounds.Left <= monitorBounds.Left + tol &&
               windowBounds.Top <= monitorBounds.Top + tol &&
               windowBounds.Right >= monitorBounds.Right - tol &&
               windowBounds.Bottom >= monitorBounds.Bottom - tol;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _hookThread.ForegroundSignal -= OnForegroundSignal;
        _displayManager.MonitorsChanged -= OnMonitorsChanged;
        _watchRefCounts.Clear();
    }
}
