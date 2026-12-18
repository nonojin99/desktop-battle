using System.Runtime.InteropServices;
using System.Windows.Interop;
using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Win32;

namespace DesktopCompanion.Shell;

/// <summary>
/// Enumerates all physical monitors in canonical ScreenPx with Per-Monitor V2 DPI scaling.
/// Uses a dedicated top-level hidden window (NOT HWND_MESSAGE) so OS broadcasts such as
/// WM_DISPLAYCHANGE and WM_SETTINGCHANGE(SPI_SETWORKAREA) are reliably delivered.
/// </summary>
internal sealed class DisplayManager : IDisposable
{
    private readonly HwndSource _broadcastSource;
    private readonly List<MonitorInfo> _monitors = new(4);
    private bool _disposed;

    public IReadOnlyList<MonitorInfo> Monitors => _monitors;

    public MonitorInfo PrimaryMonitor
    {
        get
        {
            for (int i = 0; i < _monitors.Count; i++)
            {
                if (_monitors[i].IsPrimary)
                {
                    return _monitors[i];
                }
            }

            return _monitors.Count > 0
                ? _monitors[0]
                : MonitorInfo.Create(0, "PRIMARY", new PxRect(0, 0, 1920, 1080), new PxRect(0, 0, 1920, 1040), 96, true);
        }
    }

    public event Action<IReadOnlyList<MonitorInfo>>? MonitorsChanged;

    public DisplayManager()
    {
        // Top-level (ParentWindow = 0) 0x0 hidden window receives WM_DISPLAYCHANGE & WM_SETTINGCHANGE.
        var parameters = new HwndSourceParameters("DesktopCompanion_DisplayBroadcastListener")
        {
            Width = 0,
            Height = 0,
            PositionX = -32000,
            PositionY = -32000,
            ParentWindow = 0,
            WindowStyle = unchecked((int)NativeConstants.WS_POPUP),
            ExtendedWindowStyle = (int)(NativeConstants.WS_EX_TOOLWINDOW | NativeConstants.WS_EX_NOACTIVATE)
        };

        _broadcastSource = new HwndSource(parameters);
        _broadcastSource.AddHook(BroadcastWndProc);

        Refresh(notify: false);
    }

    public void Refresh(bool notify = true)
    {
        var collected = new List<MonitorInfo>(4);

        MonitorEnumProc callback = (nint hMonitor, nint _, ref RECT _, nint _) =>
        {
            var info = new MONITORINFOEXW
            {
                cbSize = Marshal.SizeOf<MONITORINFOEXW>()
            };

            if (User32.GetMonitorInfoW(hMonitor, ref info))
            {
                int dpi = Shcore.GetEffectiveDpi(hMonitor);
                var bounds = new PxRect(info.rcMonitor.Left, info.rcMonitor.Top, info.rcMonitor.Right, info.rcMonitor.Bottom);
                var work = new PxRect(info.rcWork.Left, info.rcWork.Top, info.rcWork.Right, info.rcWork.Bottom);
                bool isPrimary = (info.dwFlags & NativeConstants.MONITORINFOF_PRIMARY) != 0;
                string name = string.IsNullOrWhiteSpace(info.szDevice) ? $"DISPLAY_{collected.Count + 1}" : info.szDevice;
                collected.Add(MonitorInfo.Create(hMonitor, name, bounds, work, dpi, isPrimary));
            }

            return true;
        };

        User32.EnumDisplayMonitors(0, 0, callback, 0);

        if (collected.Count == 0)
        {
            collected.Add(MonitorInfo.Create(
                0,
                "PRIMARY",
                new PxRect(0, 0, 1920, 1080),
                new PxRect(0, 0, 1920, 1040),
                96,
                isPrimary: true));
        }

        bool changed = HasTopologyChanged(collected);
        _monitors.Clear();
        _monitors.AddRange(collected);

        if (notify && changed)
        {
            Log.Info($"Display topology updated: {_monitors.Count} monitor(s).");
            MonitorsChanged?.Invoke(_monitors);
        }
    }

    public MonitorInfo GetMonitorAt(PxPoint pointPx)
    {
        if (_monitors.Count == 0)
        {
            return PrimaryMonitor;
        }

        for (int i = 0; i < _monitors.Count; i++)
        {
            if (_monitors[i].BoundsPx.Contains(pointPx))
            {
                return _monitors[i];
            }
        }

        MonitorInfo nearest = _monitors[0];
        double bestDistSq = double.PositiveInfinity;
        for (int i = 0; i < _monitors.Count; i++)
        {
            PxRect r = _monitors[i].BoundsPx;
            double cx = Math.Clamp(pointPx.X, r.Left, r.Right);
            double cy = Math.Clamp(pointPx.Y, r.Top, r.Bottom);
            double dx = pointPx.X - cx;
            double dy = pointPx.Y - cy;
            double d2 = (dx * dx) + (dy * dy);
            if (d2 < bestDistSq)
            {
                bestDistSq = d2;
                nearest = _monitors[i];
            }
        }

        return nearest;
    }

    public MonitorInfo? FindByHandle(nint handle)
    {
        for (int i = 0; i < _monitors.Count; i++)
        {
            if (_monitors[i].Handle == handle)
            {
                return _monitors[i];
            }
        }

        return null;
    }

    public PxRect GetWorkAreaPx(PxPoint pointPx)
    {
        MonitorInfo mon = GetMonitorAt(pointPx);
        return mon.WorkAreaPx.IsEmpty ? mon.BoundsPx : mon.WorkAreaPx;
    }

    private nint BroadcastWndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == NativeConstants.WM_DISPLAYCHANGE)
        {
            Refresh(notify: true);
        }
        else if (msg == NativeConstants.WM_SETTINGCHANGE)
        {
            uint action = (uint)wParam.ToInt64();
            if (action == NativeConstants.SPI_SETWORKAREA || action == 0)
            {
                Refresh(notify: true);
            }
        }

        return 0;
    }

    private bool HasTopologyChanged(List<MonitorInfo> next)
    {
        if (_monitors.Count != next.Count)
        {
            return true;
        }

        for (int i = 0; i < next.Count; i++)
        {
            if (_monitors[i] != next[i])
            {
                return true;
            }
        }

        return false;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _broadcastSource.RemoveHook(BroadcastWndProc);
        _broadcastSource.Dispose();
    }
}
