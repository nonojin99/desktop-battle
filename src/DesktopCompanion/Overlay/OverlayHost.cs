using System.Windows;
using System.Windows.Interop;
using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Modules.Vfx;
using DesktopCompanion.Shell;
using DesktopCompanion.Win32;
using WpfPoint = System.Windows.Point;

namespace DesktopCompanion.Overlay;

/// <summary>
/// Owns MessageWindow (HWND_MESSAGE), DisplayManager (top-level broadcast listener),
/// per-monitor FxLayerWindows, and interactive window policy management for Stages 4–5 bubbles.
/// </summary>
internal sealed class OverlayHost : IOverlayHost, IDisposable
{
    private readonly MessageWindow _messageWindow;
    private readonly DisplayManager _displayManager;
    private readonly Dictionary<nint, FxLayerWindow> _fxLayers = new();
    private readonly List<WeakReference<Window>> _interactiveWindows = new();

    private VfxSpriteLibrary? _vfxSprites;
    private bool _reduceFlashing;
    private ISuppressionController? _suppression;
    private bool _disposed;

    public nint MessageHwnd => _messageWindow.Handle;

    public IReadOnlyList<MonitorInfo> Monitors => _displayManager.Monitors;

    public DisplayManager DisplayManager => _displayManager;

    public MessageWindow MessageWindow => _messageWindow;

    public OverlayHost(
        MessageWindow messageWindow,
        DisplayManager displayManager,
        VfxSpriteLibrary? vfxSprites = null,
        bool reduceFlashing = false)
    {
        _messageWindow = messageWindow ?? throw new ArgumentNullException(nameof(messageWindow));
        _displayManager = displayManager ?? throw new ArgumentNullException(nameof(displayManager));
        _vfxSprites = vfxSprites;
        _reduceFlashing = reduceFlashing;

        RebuildFxLayers();
        _displayManager.MonitorsChanged += OnMonitorsChanged;
    }

    public void AttachVfxSpriteLibrary(VfxSpriteLibrary spriteLibrary)
    {
        _vfxSprites = spriteLibrary ?? throw new ArgumentNullException(nameof(spriteLibrary));
        foreach (FxLayerWindow layer in _fxLayers.Values)
        {
            layer.AttachSpriteLibrary(_vfxSprites);
        }
    }

    public void SetReduceFlashing(bool reduceFlashing)
    {
        _reduceFlashing = reduceFlashing;
        foreach (FxLayerWindow layer in _fxLayers.Values)
        {
            layer.SetReduceFlashing(reduceFlashing);
        }
    }

    public void AttachSuppression(ISuppressionController suppression)
    {
        if (_suppression is not null)
        {
            _suppression.StateChanged -= OnSuppressionChanged;
        }

        _suppression = suppression;
        _suppression.StateChanged += OnSuppressionChanged;
        ApplySuppressionToLayers(_suppression.State);
    }

    public MonitorInfo GetMonitorAt(PxPoint pointPx) => _displayManager.GetMonitorAt(pointPx);

    public PxRect GetWorkAreaPx(PxPoint pointPx) => _displayManager.GetWorkAreaPx(pointPx);

    public WpfPoint ToLocalDip(PxPoint pointPx, out MonitorInfo monitor)
    {
        monitor = _displayManager.GetMonitorAt(pointPx);
        PxPoint local = monitor.ToLocalDip(pointPx);
        return new WpfPoint(local.X, local.Y);
    }

    public PxPoint ToPx(WpfPoint localDip, MonitorInfo monitor) =>
        monitor.FromLocalDip(new PxPoint(localDip.X, localDip.Y));

    public void RegisterWndProcHandler(int msg, Func<nint, nint, bool> handler) =>
        _messageWindow.RegisterWndProcHandler(msg, handler);

    public void UnregisterWndProcHandler(int msg, Func<nint, nint, bool> handler) =>
        _messageWindow.UnregisterWndProcHandler(msg, handler);

    /// <summary>
    /// Applies non-activating interactive window policy for Stage 4–5 speech bubble windows:
    /// keeps Owner = null (#8 §4.4), WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE, topmost re-assertion,
    /// and suppression hide/show sync.
    /// </summary>
    public void ApplyInteractiveWindowPolicy(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        window.Owner = null;
        window.ShowInTaskbar = false;
        window.ShowActivated = false;
        window.Topmost = true;

        void ApplyStyle()
        {
            nint hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == 0)
            {
                return;
            }

            long exStyle = User32.GetWindowLongPtr(hwnd, NativeConstants.GWL_EXSTYLE).ToInt64();
            exStyle |= NativeConstants.WS_EX_TOOLWINDOW | NativeConstants.WS_EX_NOACTIVATE;
            User32.SetWindowLongPtr(hwnd, NativeConstants.GWL_EXSTYLE, new nint(exStyle));
        }

        if (new WindowInteropHelper(window).Handle != 0)
        {
            ApplyStyle();
        }
        else
        {
            window.SourceInitialized += (_, _) => ApplyStyle();
        }

        _interactiveWindows.Add(new WeakReference<Window>(window));
    }

    public FxLayerWindow? GetFxLayerAt(PxPoint pointPx)
    {
        MonitorInfo mon = _displayManager.GetMonitorAt(pointPx);
        if (_fxLayers.TryGetValue(mon.Handle, out FxLayerWindow? layer))
        {
            return layer;
        }

        return _fxLayers.Values.FirstOrDefault();
    }

    public FxLayerWindow? GetFxLayerForMonitor(nint monitorHandle) =>
        _fxLayers.TryGetValue(monitorHandle, out FxLayerWindow? layer) ? layer : null;

    public IReadOnlyCollection<FxLayerWindow> FxLayers => _fxLayers.Values;

    public void ClearAllWeather(bool releaseBitmaps = false)
    {
        foreach (FxLayerWindow layer in _fxLayers.Values)
        {
            layer.ClearWeather(releaseBitmaps);
        }
    }

    public bool HasActiveFx()
    {
        foreach (FxLayerWindow layer in _fxLayers.Values)
        {
            if (layer.HasActiveEffects)
            {
                return true;
            }
        }

        return false;
    }

    public void UpdateFxLayers(double dtSec)
    {
        foreach (FxLayerWindow layer in _fxLayers.Values)
        {
            layer.UpdateEffects(dtSec);
        }
    }

    public void ReassertTopmost()
    {
        foreach (FxLayerWindow layer in _fxLayers.Values)
        {
            layer.ReassertTopmost();
        }

        for (int i = _interactiveWindows.Count - 1; i >= 0; i--)
        {
            if (!_interactiveWindows[i].TryGetTarget(out Window? win))
            {
                _interactiveWindows.RemoveAt(i);
                continue;
            }

            if (win.IsVisible)
            {
                nint hwnd = new WindowInteropHelper(win).Handle;
                if (hwnd != 0)
                {
                    User32.SetWindowPos(
                        hwnd,
                        NativeConstants.HWND_TOPMOST,
                        0, 0, 0, 0,
                        NativeConstants.SWP_NOMOVE | NativeConstants.SWP_NOSIZE | NativeConstants.SWP_NOACTIVATE);
                }
            }
        }
    }

    private void OnMonitorsChanged(IReadOnlyList<MonitorInfo> _)
    {
        if (!_disposed)
        {
            RebuildFxLayers();
        }
    }

    private void OnSuppressionChanged(SuppressionState state)
    {
        if (!_disposed)
        {
            ApplySuppressionToLayers(state);
        }
    }

    private void ApplySuppressionToLayers(SuppressionState state)
    {
        foreach (KeyValuePair<nint, FxLayerWindow> kv in _fxLayers)
        {
            bool hidden = state == SuppressionState.Dormant ||
                          (_suppression?.IsMonitorHidden(kv.Key) ?? false);
            kv.Value.SetSuppressed(hidden);
        }

        if (state == SuppressionState.Dormant)
        {
            for (int i = _interactiveWindows.Count - 1; i >= 0; i--)
            {
                if (_interactiveWindows[i].TryGetTarget(out Window? win) && win.IsVisible)
                {
                    win.Hide();
                }
            }
        }
    }

    private void RebuildFxLayers()
    {
        IReadOnlyList<MonitorInfo> monitors = _displayManager.Monitors;
        var activeHandles = new HashSet<nint>();

        for (int i = 0; i < monitors.Count; i++)
        {
            MonitorInfo m = monitors[i];
            activeHandles.Add(m.Handle);
            if (_fxLayers.TryGetValue(m.Handle, out FxLayerWindow? existing))
            {
                existing.ApplyMonitorGeometry(m);
            }
            else
            {
                var layer = new FxLayerWindow(m, _vfxSprites, _reduceFlashing);
                _fxLayers[m.Handle] = layer;
            }
        }

        var toRemove = new List<nint>();
        foreach (nint handle in _fxLayers.Keys)
        {
            if (!activeHandles.Contains(handle))
            {
                toRemove.Add(handle);
            }
        }

        for (int i = 0; i < toRemove.Count; i++)
        {
            nint h = toRemove[i];
            _fxLayers[h].Close();
            _fxLayers.Remove(h);
        }

        if (_suppression is not null)
        {
            ApplySuppressionToLayers(_suppression.State);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _displayManager.MonitorsChanged -= OnMonitorsChanged;
        if (_suppression is not null)
        {
            _suppression.StateChanged -= OnSuppressionChanged;
        }

        foreach (FxLayerWindow layer in _fxLayers.Values)
        {
            layer.Close();
        }

        _fxLayers.Clear();
    }
}
