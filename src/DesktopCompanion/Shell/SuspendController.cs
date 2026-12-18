using System.Windows.Threading;
using DesktopCompanion.Core.Config;
using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Win32;

namespace DesktopCompanion.Shell;

/// <summary>
/// Evaluates overlay suppression priority:
/// Dormant &gt; MonitorHidden &gt; PresentationPresenter &gt; PresentationGhost &gt; Active.
/// Exempts PowerPoint slide-show windows (ClassName == "screenClass" &amp;&amp; ProcessName == "powerpnt")
/// from MonitorHidden so Stage 5 presenter handshake operates cleanly.
/// Anti-cheat safe: uses PROCESS_QUERY_LIMITED_INFORMATION only.
/// </summary>
internal sealed class SuspendController : ISuppressionController, IDisposable
{
    private sealed class PresentationLease : IDisposable
    {
        private readonly SuspendController _owner;
        private readonly string _moduleId;
        private int _disposed;

        public PresentationLease(SuspendController owner, string moduleId)
        {
            _owner = owner;
            _moduleId = moduleId;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _owner.ReleasePresentationMode(_moduleId);
            }
        }
    }

    private readonly MessageWindow _messageWindow;
    private readonly WindowTracker _windowTracker;
    private readonly DisplayManager _displayManager;
    private readonly Func<double> _clockSec;
    private readonly DispatcherTimer _pollTimer;
    private readonly Dictionary<string, PresentationPolicy> _presentationLeases = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<nint> _hiddenMonitors = new();
    private readonly HashSet<nint> _previousHiddenMonitors = new();

    private SuppressionSettings _settings;
    private bool _sessionLocked;
    private bool _wtsRegistered;
    private SuppressionState _state = SuppressionState.Active;
    private bool _disposed;

    public SuppressionState State => _state;

    public event Action<SuppressionState>? StateChanged;

    public SuspendController(
        MessageWindow messageWindow,
        WindowTracker windowTracker,
        DisplayManager displayManager,
        SuppressionSettings settings,
        Dispatcher uiDispatcher,
        Func<double> clockSec)
    {
        _messageWindow = messageWindow ?? throw new ArgumentNullException(nameof(messageWindow));
        _windowTracker = windowTracker ?? throw new ArgumentNullException(nameof(windowTracker));
        _displayManager = displayManager ?? throw new ArgumentNullException(nameof(displayManager));
        _settings = settings ?? new SuppressionSettings();
        _clockSec = clockSec ?? throw new ArgumentNullException(nameof(clockSec));

        _messageWindow.RegisterWndProcHandler(NativeConstants.WM_WTSSESSION_CHANGE, OnWtsSessionChange);
        try
        {
            _wtsRegistered = Wtsapi32.WTSRegisterSessionNotification(_messageWindow.Handle, NativeConstants.NOTIFY_FOR_THIS_SESSION);
        }
        catch (Exception ex)
        {
            Log.Warn($"WTSRegisterSessionNotification unavailable: {ex.Message}");
        }

        _windowTracker.ForegroundWindowChanged += OnForegroundWindowChanged;

        _pollTimer = new DispatcherTimer(DispatcherPriority.Background, uiDispatcher)
        {
            Interval = TimeSpan.FromSeconds(2)
        };
        _pollTimer.Tick += (_, _) => Evaluate();
        _pollTimer.Start();

        Evaluate();
    }

    public void UpdateSettings(SuppressionSettings settings)
    {
        _settings = settings ?? new SuppressionSettings();
        Evaluate();
    }

    public bool IsMonitorHidden(nint monitorHandle)
    {
        if (_state == SuppressionState.Dormant)
        {
            return true;
        }

        return _hiddenMonitors.Contains(monitorHandle);
    }

    public IDisposable AcquirePresentationMode(string moduleId, PresentationPolicy policy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleId);
        _presentationLeases[moduleId] = policy;
        Evaluate();
        return new PresentationLease(this, moduleId);
    }

    private void ReleasePresentationMode(string moduleId)
    {
        if (_presentationLeases.Remove(moduleId))
        {
            Evaluate();
        }
    }

    private void OnForegroundWindowChanged(WindowSnapshot? _)
    {
        Evaluate();
    }

    private bool OnWtsSessionChange(nint wParam, nint lParam)
    {
        int code = unchecked((int)wParam.ToInt64());
        if (code == NativeConstants.WTS_SESSION_LOCK ||
            code == NativeConstants.WTS_CONSOLE_DISCONNECT ||
            code == NativeConstants.WTS_REMOTE_DISCONNECT)
        {
            _sessionLocked = true;
            Evaluate();
        }
        else if (code == NativeConstants.WTS_SESSION_UNLOCK ||
                 code == NativeConstants.WTS_CONSOLE_CONNECT ||
                 code == NativeConstants.WTS_REMOTE_CONNECT)
        {
            _sessionLocked = false;
            Evaluate();
        }

        return false;
    }

    public void Evaluate()
    {
        if (_disposed)
        {
            return;
        }

        _previousHiddenMonitors.Clear();
        foreach (nint h in _hiddenMonitors)
        {
            _previousHiddenMonitors.Add(h);
        }

        _hiddenMonitors.Clear();

        SuppressionState next = ComputeState();
        bool hiddenSetChanged = !_previousHiddenMonitors.SetEquals(_hiddenMonitors);

        if (next != _state || hiddenSetChanged)
        {
            if (next != _state)
            {
                Log.Info($"Suppression state changed: {_state} -> {next}");
            }

            _state = next;
            StateChanged?.Invoke(next);
        }
    }

    private SuppressionState ComputeState()
    {
        // 1. Highest priority: Session locked -> Dormant.
        if (_sessionLocked)
        {
            return SuppressionState.Dormant;
        }

        WindowSnapshot? fg = _windowTracker.QueryForegroundSnapshot(_clockSec());

        bool isPowerPointSlideShow = fg is not null &&
            fg.ClassName.Equals("screenClass", StringComparison.OrdinalIgnoreCase) &&
            fg.ProcessName.Equals("powerpnt", StringComparison.OrdinalIgnoreCase);

        // 2. Configured game process list -> Dormant.
        if (fg is not null && !string.IsNullOrEmpty(fg.ProcessName) && IsConfiguredGameProcess(fg.ProcessName))
        {
            return SuppressionState.Dormant;
        }

        // 3. Query OS user notification state (QUNS).
        QUERY_USER_NOTIFICATION_STATE quns = Shell32.QueryUserNotificationState();

        if (quns == QUERY_USER_NOTIFICATION_STATE.QUNS_NOT_PRESENT)
        {
            return SuppressionState.Dormant;
        }

        if (quns == QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN)
        {
            if (_settings.DormantOnExclusiveFullscreen)
            {
                return SuppressionState.Dormant;
            }

            if (fg is not null && fg.MonitorHandle != 0)
            {
                _hiddenMonitors.Add(fg.MonitorHandle);
                return SuppressionState.MonitorHidden;
            }
        }

        if (quns == QUERY_USER_NOTIFICATION_STATE.QUNS_BUSY && !isPowerPointSlideShow)
        {
            if (_settings.DormantOnExclusiveFullscreen && fg is not null && fg.IsFullscreen)
            {
                return SuppressionState.Dormant;
            }

            if (_settings.HideOnFullscreen && fg is not null && fg.MonitorHandle != 0)
            {
                _hiddenMonitors.Add(fg.MonitorHandle);
                return SuppressionState.MonitorHidden;
            }
        }

        // 4. Borderless fullscreen coverage check on foreground window (EXEMPT PowerPoint screenClass!).
        if (_settings.HideOnFullscreen && fg is not null && fg.IsFullscreen && !isPowerPointSlideShow)
        {
            nint monHandle = fg.MonitorHandle != 0
                ? fg.MonitorHandle
                : _displayManager.GetMonitorAt(fg.BoundsPx.Center).Handle;
            _hiddenMonitors.Add(monHandle);
            return SuppressionState.MonitorHidden;
        }

        // 5. Presentation mode (QUNS_PRESENTATION_MODE == 4 or PowerPoint screenClass slide show).
        if (quns == QUERY_USER_NOTIFICATION_STATE.QUNS_PRESENTATION_MODE || isPowerPointSlideShow)
        {
            return HasPresenterActiveLease()
                ? SuppressionState.PresentationPresenter
                : SuppressionState.PresentationGhost;
        }

        return SuppressionState.Active;
    }

    private bool HasPresenterActiveLease()
    {
        foreach (PresentationPolicy policy in _presentationLeases.Values)
        {
            if (policy == PresentationPolicy.PresenterActive)
            {
                return true;
            }
        }

        return false;
    }

    private bool IsConfiguredGameProcess(string processNameLower)
    {
        List<string>? games = _settings.GameProcesses;
        if (games is null || games.Count == 0)
        {
            return false;
        }

        for (int i = 0; i < games.Count; i++)
        {
            if (string.Equals(games[i], processNameLower, StringComparison.OrdinalIgnoreCase))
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
        _pollTimer.Stop();
        _windowTracker.ForegroundWindowChanged -= OnForegroundWindowChanged;
        _messageWindow.UnregisterWndProcHandler(NativeConstants.WM_WTSSESSION_CHANGE, OnWtsSessionChange);

        if (_wtsRegistered)
        {
            try
            {
                Wtsapi32.WTSUnRegisterSessionNotification(_messageWindow.Handle);
            }
            catch
            {
                // Ignore shutdown failures.
            }

            _wtsRegistered = false;
        }
    }
}
