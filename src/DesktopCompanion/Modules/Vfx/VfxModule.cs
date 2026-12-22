using System.Diagnostics;
using System.IO;
using DesktopCompanion.Core.Config;
using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Core.Vfx;
using DesktopCompanion.Modules.Ambient;
using DesktopCompanion.Modules.Physics;
using DesktopCompanion.Overlay;
using DesktopCompanion.Shell;
using DesktopCompanion.Win32;

namespace DesktopCompanion.Modules.Vfx;

/// <summary>
/// Stage 3 Cinematic VFX module: loads <c>vfx_rules.default.json</c> (with optional
/// <c>%APPDATA%\DesktopCompanion\vfx_rules.json</c> override), wires global preset hotkeys
/// (<c>Ctrl+Alt+1..3</c>), observe-only <c>WH_KEYBOARD_LL</c> (<see cref="KeyChordObserver"/>),
/// <see cref="AmbientModule.SystemAlertRaised"/>, debounced closed-window detection, opt-in
/// WASAPI loopback beat detection (<see cref="AudioBeatMonitor"/>), smart ScreenPx anchor geometry,
/// brief character VFX poses (never overriding UserDrag), and the "시네마틱 VFX (Stage 3)" tray submenu.
/// </summary>
internal sealed class VfxModule : ICompanionModule
{
    private const string TraySectionId = "stage3Vfx";
    private const string HotkeyPreset1Id = "vfxPreset1";
    private const string HotkeyPreset2Id = "vfxPreset2";
    private const string HotkeyPreset3Id = "vfxPreset3";
    private const double MinClosedWindowWidthPx = 200.0;
    private const double MinClosedWindowHeightPx = 150.0;
    private const double DisplayChangeDebounceSec = 1.5;
    private const int MaxClosedWindowsPerBatch = 3;

    private readonly record struct TrackedWindowInfo(PxRect BoundsPx, double LastSeenSec);

    private readonly ResourceResolver _resources;
    private readonly AmbientModule _ambientModule;
    private readonly Func<double> _clockSec;
    private readonly Dictionary<nint, TrackedWindowInfo> _trackedWindows = new(64);
    private readonly HashSet<nint> _currentHwndScratch = new(64);
    private readonly List<PxRect> _vanishedRectsScratch = new(8);
    private readonly KeyChordMatch[] _chordMatchScratch = new KeyChordMatch[4];

    private ICompanionHost? _host;
    private VfxRuleSet _ruleSet = VfxRuleLoader.CreateBuiltInDefaults();
    private KeyChordTracker _chordTracker = new();
    private VfxTriggerEngine _engine = new(VfxRuleLoader.CreateBuiltInDefaults());
    private KeyChordObserver? _keyObserver;
    private AudioBeatMonitor? _audioMonitor;

    private bool _hasBaselineSnapshot;
    private int _lastMonitorCount;
    private double _ignoreCloseUntilSec;
    private bool _paused;
    private bool _running;
    private bool _disposed;

    public string ModuleId => "stage3Vfx";

    public string DisplayName => "Stage 3: Cinematic VFX";

    public ModuleNeeds Needs => ModuleNeeds.WindowTracking | ModuleNeeds.GlobalKeyHook;

    public VfxModule(ResourceResolver resources, AmbientModule ambientModule, Func<double> clockSec)
    {
        _resources = resources ?? throw new ArgumentNullException(nameof(resources));
        _ambientModule = ambientModule ?? throw new ArgumentNullException(nameof(ambientModule));
        _clockSec = clockSec ?? throw new ArgumentNullException(nameof(clockSec));
    }

    public void Initialize(ICompanionHost host)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));

        LoadRulesAndInitializeEngine(host.Settings.Vfx);

        _keyObserver = new KeyChordObserver(host.Ui, _clockSec, host.Settings.Vfx.IgnoreInjectedKeys);
        _audioMonitor = new AudioBeatMonitor(host.Ui, _clockSec, host.Settings.Vfx.BeatSensitivity);
    }

    public void Start()
    {
        if (_disposed || _running || _host is null)
        {
            return;
        }

        _running = true;
        _hasBaselineSnapshot = false;
        _trackedWindows.Clear();
        _lastMonitorCount = _host.Overlay.Monitors.Count;
        _ignoreCloseUntilSec = _clockSec() + DisplayChangeDebounceSec;

        if (_keyObserver is not null)
        {
            _keyObserver.KeySampled += OnKeySampled;
        }

        if (_audioMonitor is not null)
        {
            _audioMonitor.BeatDetected += OnBeatDetected;
        }

        _ambientModule.SystemAlertRaised += OnSystemAlertRaised;
        _host.Windows.SnapshotUpdated += OnSnapshotUpdated;
        _host.Suppression.StateChanged += OnSuppressionStateChanged;

        RegisterPresetHotkeys();
        _host.Tray.RegisterSection(TraySectionId, 40, BuildTrayItems);

        if (_host.Vfx is VfxBus bus)
        {
            bus.UpdateSettings(_host.Settings.Vfx);
        }

        SyncRuntimeMonitors();
    }

    public void Stop()
    {
        if (!_running)
        {
            return;
        }

        _running = false;

        _keyObserver?.SetActive(false);
        _audioMonitor?.SetActive(false);

        if (_keyObserver is not null)
        {
            _keyObserver.KeySampled -= OnKeySampled;
        }

        if (_audioMonitor is not null)
        {
            _audioMonitor.BeatDetected -= OnBeatDetected;
        }

        _ambientModule.SystemAlertRaised -= OnSystemAlertRaised;

        if (_host is not null)
        {
            _host.Windows.SnapshotUpdated -= OnSnapshotUpdated;
            _host.Suppression.StateChanged -= OnSuppressionStateChanged;
            _host.Hotkeys.Unregister(HotkeyPreset1Id);
            _host.Hotkeys.Unregister(HotkeyPreset2Id);
            _host.Hotkeys.Unregister(HotkeyPreset3Id);
            _host.Tray.UnregisterSection(TraySectionId);

            if (_host.Characters.Primary is CharacterAgent agent)
            {
                agent.ClearVfxPose();
            }
        }

        _chordTracker.Reset();
        _trackedWindows.Clear();
        _hasBaselineSnapshot = false;
    }

    public void OnSettingsChanged(CompanionSettings settings)
    {
        if (_disposed || settings is null)
        {
            return;
        }

        VfxSettings vfx = settings.Vfx;
        _engine.UpdateSettings(vfx);

        if (_keyObserver is not null)
        {
            _keyObserver.IgnoreInjectedKeys = vfx.IgnoreInjectedKeys;
        }

        if (_audioMonitor is not null)
        {
            _audioMonitor.Sensitivity = vfx.BeatSensitivity;
        }

        if (_host?.Vfx is VfxBus bus)
        {
            bus.UpdateSettings(vfx);
        }

        if (_running)
        {
            SyncRuntimeMonitors();
            _host?.Tray.RequestRebuild();
        }
    }

    /// <summary>
    /// Called by <see cref="CompanionHost"/> when global pause toggles so the keyboard hook
    /// and WASAPI loopback capture are completely deactivated while paused.
    /// </summary>
    public void SetPaused(bool paused)
    {
        if (_paused == paused)
        {
            return;
        }

        _paused = paused;
        if (paused)
        {
            _chordTracker.Reset();
        }

        if (_running)
        {
            SyncRuntimeMonitors();
        }
    }

    private void LoadRulesAndInitializeEngine(VfxSettings settings)
    {
        string? defaultJson = null;
        try
        {
            if (_resources.Exists("vfx_rules.default.json"))
            {
                defaultJson = _resources.ReadAllText("vfx_rules.default.json");
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"VfxModule failed reading embedded vfx_rules.default.json: {ex.Message}");
        }

        string userRulesPath = ResolveUserRulesPath(settings);
        _ruleSet = VfxRuleLoader.LoadFromFile(userRulesPath, defaultJson);
        if (_ruleSet.HasWarnings)
        {
            for (int i = 0; i < _ruleSet.Warnings.Count; i++)
            {
                Log.Warn($"VfxRuleLoader: {_ruleSet.Warnings[i]}");
            }
        }

        _chordTracker = new KeyChordTracker(_ruleSet.Rules, ignoreInjectedKeys: settings.IgnoreInjectedKeys);
        _engine = new VfxTriggerEngine(_ruleSet, settings);
    }

    private void RegisterPresetHotkeys()
    {
        if (_host is null)
        {
            return;
        }

        HotkeySettings hk = _host.Settings.Hotkeys;
        _host.Hotkeys.Register(HotkeyPreset1Id, hk.VfxPreset1, () => TriggerPresetHotkey(1, hk.VfxPreset1));
        _host.Hotkeys.Register(HotkeyPreset2Id, hk.VfxPreset2, () => TriggerPresetHotkey(2, hk.VfxPreset2));
        _host.Hotkeys.Register(HotkeyPreset3Id, hk.VfxPreset3, () => TriggerPresetHotkey(3, hk.VfxPreset3));
    }

    private void TriggerPresetHotkey(int presetSlot, string gesture)
    {
        if (!_running || _disposed || _paused || _host is null)
        {
            return;
        }

        double now = _clockSec();
        PxPoint charAnchor = GetCharacterAnchorPx();
        PxPoint cursorPx = GetCursorPx(charAnchor);

        TriggerSignal signal = TriggerSignal.PresetHotkey(
            presetSlot: presetSlot,
            timestampSec: now,
            characterAnchorPx: charAnchor,
            cursorPx: cursorPx,
            hotkeyGesture: gesture);

        EvaluateAndDispatch(signal);
    }

    private void TriggerQuickMenuPreset(int? presetSlot, string effectId)
    {
        if (!_running || _disposed || _paused || _host is null)
        {
            return;
        }

        double now = _clockSec();
        PxPoint charAnchor = GetCharacterAnchorPx();
        PxPoint cursorPx = GetCursorPx(charAnchor);

        TriggerSignal signal = TriggerSignal.PresetHotkey(
            presetSlot: presetSlot ?? 0,
            timestampSec: now,
            characterAnchorPx: charAnchor,
            cursorPx: cursorPx,
            effectIdOverride: effectId) with
        {
            PresetSlot = presetSlot
        };

        EvaluateAndDispatch(signal);
    }

    private void OnKeySampled(KeyPressSample sample)
    {
        if (!_running || _disposed || _paused || _host is null)
        {
            return;
        }

        int count = _chordTracker.Process(sample, _chordMatchScratch);
        if (count == 0)
        {
            return;
        }

        PxPoint charAnchor = GetCharacterAnchorPx();
        PxRect? fgRect = GetForegroundWindowRectPx();

        for (int i = 0; i < count; i++)
        {
            TriggerSignal signal = TriggerSignal.FromKeyChord(
                match: _chordMatchScratch[i],
                timestampSec: sample.TimestampSec,
                characterAnchorPx: charAnchor,
                foregroundWindowRectPx: fgRect);

            EvaluateAndDispatch(signal);
        }
    }

    private void OnSystemAlertRaised(SystemAlert alert)
    {
        if (!_running || _disposed || _paused || _host is null)
        {
            return;
        }

        TriggerSignal signal = TriggerSignal.FromSystemAlert(
            alert: alert,
            timestampSec: _clockSec(),
            characterAnchorPx: GetCharacterAnchorPx());

        EvaluateAndDispatch(signal);
    }

    private void OnBeatDetected(double normalizedIntensity)
    {
        if (!_running || _disposed || _paused || _host is null)
        {
            return;
        }

        TriggerSignal signal = TriggerSignal.FromAudioBeat(
            beatStrength: normalizedIntensity,
            timestampSec: _clockSec(),
            characterAnchorPx: GetCharacterAnchorPx());

        EvaluateAndDispatch(signal);
    }

    private void OnSnapshotUpdated(DesktopSnapshot snapshot)
    {
        if (!_running || _disposed || _host is null)
        {
            return;
        }

        double now = snapshot.TimestampSec > 0.0 ? snapshot.TimestampSec : _clockSec();

        // Debounce display topology changes so monitor connect/disconnect never triggers false window-close puffs.
        if (snapshot.Monitors.Count != _lastMonitorCount)
        {
            _lastMonitorCount = snapshot.Monitors.Count;
            _ignoreCloseUntilSec = now + DisplayChangeDebounceSec;
            RebuildTrackedWindowsBaseline(snapshot, now);
            return;
        }

        if (!_hasBaselineSnapshot)
        {
            RebuildTrackedWindowsBaseline(snapshot, now);
            return;
        }

        _currentHwndScratch.Clear();
        for (int i = 0; i < snapshot.Windows.Count; i++)
        {
            WindowSnapshot w = snapshot.Windows[i];
            _currentHwndScratch.Add(w.Hwnd);

            if (!w.IsMinimized &&
                !w.IsCloaked &&
                w.BoundsPx.Width >= MinClosedWindowWidthPx &&
                w.BoundsPx.Height >= MinClosedWindowHeightPx)
            {
                _trackedWindows[w.Hwnd] = new TrackedWindowInfo(w.BoundsPx, now);
            }
            else
            {
                _trackedWindows.Remove(w.Hwnd);
            }
        }

        _vanishedRectsScratch.Clear();
        List<nint>? toRemove = null;

        foreach (KeyValuePair<nint, TrackedWindowInfo> kv in _trackedWindows)
        {
            if (_currentHwndScratch.Contains(kv.Key))
            {
                continue;
            }

            toRemove ??= new List<nint>(4);
            toRemove.Add(kv.Key);

            if (_paused ||
                now < _ignoreCloseUntilSec ||
                !_host.Settings.Vfx.Enabled ||
                !_host.Settings.Vfx.EnableWindowCloseVfx ||
                _host.Suppression.State != SuppressionState.Active)
            {
                continue;
            }

            // Confirm the window was actually closed/destroyed, NOT merely minimized or cloaked on another virtual desktop.
            if (IsConfirmedClosedWindow(kv.Key))
            {
                _vanishedRectsScratch.Add(kv.Value.BoundsPx);
            }
        }

        if (toRemove is not null)
        {
            for (int i = 0; i < toRemove.Count; i++)
            {
                _trackedWindows.Remove(toRemove[i]);
            }
        }

        // Ignore mass-vanish batches (e.g., workspace/desktop switch or shell restart).
        if (_vanishedRectsScratch.Count is > 0 and <= MaxClosedWindowsPerBatch)
        {
            PxRect closedBounds = _vanishedRectsScratch[0];
            TriggerSignal signal = TriggerSignal.FromWindowDestroyed(
                windowRectPx: closedBounds,
                timestampSec: now,
                characterAnchorPx: GetCharacterAnchorPx());

            EvaluateAndDispatch(signal);
        }
    }

    private void RebuildTrackedWindowsBaseline(DesktopSnapshot snapshot, double now)
    {
        _trackedWindows.Clear();
        for (int i = 0; i < snapshot.Windows.Count; i++)
        {
            WindowSnapshot w = snapshot.Windows[i];
            if (!w.IsMinimized &&
                !w.IsCloaked &&
                w.BoundsPx.Width >= MinClosedWindowWidthPx &&
                w.BoundsPx.Height >= MinClosedWindowHeightPx)
            {
                _trackedWindows[w.Hwnd] = new TrackedWindowInfo(w.BoundsPx, now);
            }
        }

        _hasBaselineSnapshot = true;
    }

    private static bool IsConfirmedClosedWindow(nint hwnd)
    {
        if (hwnd == 0)
        {
            return false;
        }

        if (!User32.IsWindow(hwnd))
        {
            return true;
        }

        // If the window still exists, skip minimized or DWM-cloaked (virtual desktop / UWP suspend) windows.
        if (User32.IsIconic(hwnd) || Dwmapi.IsWindowCloaked(hwnd))
        {
            return false;
        }

        // Hidden non-minimized non-cloaked top-level window (e.g. tray-closed app window).
        return !User32.IsWindowVisible(hwnd);
    }

    private void OnSuppressionStateChanged(SuppressionState state)
    {
        if (!_running || _disposed)
        {
            return;
        }

        if (state != SuppressionState.Active)
        {
            _chordTracker.Reset();
            if (_host?.Characters.Primary is CharacterAgent agent)
            {
                agent.ClearVfxPose();
            }
        }
        else
        {
            _ignoreCloseUntilSec = _clockSec() + DisplayChangeDebounceSec;
        }

        SyncRuntimeMonitors();
    }

    private void SyncRuntimeMonitors()
    {
        if (_host is null)
        {
            return;
        }

        VfxSettings vfx = _host.Settings.Vfx;
        SuppressionState state = _host.Suppression.State;
        bool activeDesktop = _running && !_disposed && !_paused && vfx.Enabled && state == SuppressionState.Active;

        bool enableKeyHook = activeDesktop && vfx.EnableKeyChordHook && vfx.KeyboardTriggersEnabled;
        _keyObserver?.SetActive(enableKeyHook);

        bool enableAudioBeat = activeDesktop && (vfx.EnableAudioBeatVfx || vfx.WasapiBeatEnabled);
        _audioMonitor?.SetActive(enableAudioBeat);
    }

    private void EvaluateAndDispatch(TriggerSignal signal)
    {
        if (_host is null)
        {
            return;
        }

        SuppressionState suppression = _host.Suppression.State;
        bool reduceFlashing = _host.Settings.Vfx.ReduceFlashing;

        if (!_engine.TryEvaluate(signal, suppression, out VfxTriggerAction? action, out _, reduceFlashingOverride: reduceFlashing) ||
            action is null)
        {
            return;
        }

        VfxEvent finalEvent = ApplySmartGeometry(action.Event, signal);

        // Skip if target monitor is currently hidden (e.g., borderless fullscreen video on secondary monitor).
        MonitorInfo targetMon = _host.Overlay.GetMonitorAt(finalEvent.OriginPx);
        if (_host.Suppression.IsMonitorHidden(targetMon.Handle))
        {
            return;
        }

        _host.Vfx.Emit(finalEvent);

        if (!string.IsNullOrWhiteSpace(action.SfxKey))
        {
            _host.Audio.PlaySfx(action.SfxKey, action.SfxVolumeScale);
        }

        if (action.CharacterPose.HasValue &&
            action.PoseDurationSec > 0.0 &&
            _host.Characters.Primary is CharacterAgent primaryAgent &&
            !primaryAgent.IsBeingDragged)
        {
            if (finalEvent.Kind is VfxKind.Kamehameha or VfxKind.ThunderSpear or VfxKind.OdmSlash
                    or VfxKind.DeepBreath or VfxKind.FelSlash or VfxKind.DarkArrows &&
                Math.Abs(finalEvent.TargetPx.X - finalEvent.OriginPx.X) > 20.0)
            {
                primaryAgent.FacingLeft = finalEvent.TargetPx.X < finalEvent.OriginPx.X;
            }

            primaryAgent.TryPlayVfxPose(action.CharacterPose.Value, action.PoseDurationSec);
        }
    }

    private VfxEvent ApplySmartGeometry(VfxEvent ev, TriggerSignal signal)
    {
        if (_host is null)
        {
            return ev;
        }

        PxPoint charAnchor = signal.CharacterAnchorPx ?? GetCharacterAnchorPx();
        MonitorInfo charMon = _host.Overlay.GetMonitorAt(charAnchor);
        double scale = charMon.Scale > 0.0 ? charMon.Scale : 1.0;

        switch (ev.Kind)
        {
            case VfxKind.DeepBreath:
            {
                // Sweep dragonfire diagonally across the character's current monitor work area.
                bool leftSide = charAnchor.X <= charMon.WorkAreaPx.Center.X;
                PxPoint origin = new(
                    leftSide ? charMon.WorkAreaPx.Left + (90.0 * scale) : charMon.WorkAreaPx.Right - (90.0 * scale),
                    charMon.WorkAreaPx.Top + (95.0 * scale));
                PxPoint target = new(
                    leftSide ? charMon.WorkAreaPx.Right - (90.0 * scale) : charMon.WorkAreaPx.Left + (90.0 * scale),
                    charMon.WorkAreaPx.Bottom - (48.0 * scale));
                return ev with { OriginPx = origin, TargetPx = target };
            }

            case VfxKind.Cataclysm:
            {
                // Shatter across the bottom taskbar edge of the current monitor.
                return ev with
                {
                    OriginPx = new PxPoint(charMon.WorkAreaPx.Center.X, charMon.WorkAreaPx.Bottom - (16.0 * scale)),
                    TargetPx = new PxPoint(charMon.WorkAreaPx.Center.X, charMon.WorkAreaPx.Bottom - (16.0 * scale)),
                    TargetRectPx = charMon.WorkAreaPx
                };
            }

            case VfxKind.FelSlash:
            {
                PxPoint cursor = signal.CursorPx ?? GetCursorPx(charAnchor);
                MonitorInfo cursorMon = _host.Overlay.GetMonitorAt(cursor);
                PxPoint target = cursorMon.Handle == charMon.Handle && charAnchor.DistanceTo(cursor) >= 80.0 * scale
                    ? cursor
                    : new PxPoint(
                        charAnchor.X + ((_host.Characters.Primary?.FacingLeft ?? false) ? -190.0 : 190.0) * scale,
                        charAnchor.Y);
                return ev with { OriginPx = charAnchor, TargetPx = target };
            }

            case VfxKind.DarkArrows:
            {
                PxPoint cursor = signal.CursorPx ?? GetCursorPx(charAnchor);
                MonitorInfo cursorMon = _host.Overlay.GetMonitorAt(cursor);
                PxPoint target = cursorMon.Handle == charMon.Handle ? cursor : charMon.WorkAreaPx.Center;
                return ev with
                {
                    OriginPx = new PxPoint(target.X + (220.0 * scale), charMon.WorkAreaPx.Top + (24.0 * scale)),
                    TargetPx = target
                };
            }

            case VfxKind.Kamehameha:
            {
                PxPoint cursor = signal.CursorPx ?? GetCursorPx(charAnchor);
                MonitorInfo cursorMon = _host.Overlay.GetMonitorAt(cursor);
                PxPoint target;

                if (cursorMon.Handle == charMon.Handle && Math.Abs(cursor.X - charAnchor.X) >= 180.0 * scale)
                {
                    double clampedDy = Math.Clamp(cursor.Y - charAnchor.Y, -160.0 * scale, 160.0 * scale);
                    target = new PxPoint(cursor.X, charAnchor.Y + clampedDy);
                }
                else
                {
                    // Shoot horizontally across the wider side of the character's current monitor.
                    double leftSpace = charAnchor.X - charMon.WorkAreaPx.Left;
                    double rightSpace = charMon.WorkAreaPx.Right - charAnchor.X;
                    double span = Math.Max(340.0 * scale, charMon.WorkAreaPx.Width * 0.58);
                    double targetX = rightSpace >= leftSpace
                        ? Math.Min(charMon.WorkAreaPx.Right - (24.0 * scale), charAnchor.X + span)
                        : Math.Max(charMon.WorkAreaPx.Left + (24.0 * scale), charAnchor.X - span);
                    target = new PxPoint(targetX, charAnchor.Y);
                }

                return ev with { OriginPx = charAnchor, TargetPx = target };
            }

            case VfxKind.ThunderSpear:
            {
                PxPoint target = signal.CursorPx ?? GetCursorPx(charAnchor);
                MonitorInfo targetMon = _host.Overlay.GetMonitorAt(target);
                double tScale = targetMon.Scale > 0.0 ? targetMon.Scale : 1.0;
                PxPoint origin = charAnchor;

                // If the cursor is very close to the character, launch dramatically from the upper corner.
                if (origin.DistanceTo(target) < 150.0 * tScale)
                {
                    bool fromLeft = target.X >= targetMon.WorkAreaPx.Center.X;
                    origin = new PxPoint(
                        fromLeft ? targetMon.WorkAreaPx.Left + (48.0 * tScale) : targetMon.WorkAreaPx.Right - (48.0 * tScale),
                        targetMon.WorkAreaPx.Top + (72.0 * tScale));
                }

                return ev with { OriginPx = origin, TargetPx = target };
            }

            case VfxKind.OdmSlash:
            {
                bool facingLeft = _host.Characters.Primary?.FacingLeft ?? false;
                double dir = facingLeft ? -1.0 : 1.0;
                PxPoint anchorTarget = new(
                    charAnchor.X + (dir * 190.0 * scale),
                    Math.Max(charMon.WorkAreaPx.Top + (20.0 * scale), charAnchor.Y - (140.0 * scale)));
                return ev with { OriginPx = charAnchor, TargetPx = anchorTarget };
            }

            case VfxKind.SaveFlash:
            {
                if (signal.ForegroundWindowRectPx is { IsEmpty: false } fgRect)
                {
                    return ev with
                    {
                        OriginPx = fgRect.Center,
                        TargetPx = fgRect.Center,
                        TargetRectPx = fgRect
                    };
                }

                return ev with { OriginPx = charAnchor, TargetPx = charAnchor };
            }

            case VfxKind.WindowVanish:
            {
                if (signal.WindowRectPx is { IsEmpty: false } winRect)
                {
                    return ev with
                    {
                        OriginPx = winRect.Center,
                        TargetPx = winRect.Center,
                        TargetRectPx = winRect
                    };
                }

                return ev;
            }

            default:
                return ev;
        }
    }

    private PxPoint GetCharacterAnchorPx()
    {
        if (_host is null)
        {
            return PxPoint.Zero;
        }

        ICharacterController? primary = _host.Characters.Primary;
        if (primary is not null)
        {
            MonitorInfo mon = _host.Overlay.GetMonitorAt(primary.PositionPx);
            double scale = mon.Scale > 0.0 ? mon.Scale : 1.0;
            // Offset upward from feet to torso/hands center for beams, slashes, and auras.
            return new PxPoint(primary.PositionPx.X, primary.PositionPx.Y - (48.0 * scale));
        }

        return _host.Overlay.GetWorkAreaPx(PxPoint.Zero).Center;
    }

    private static PxPoint GetCursorPx(PxPoint fallback)
    {
        return User32.GetCursorPos(out POINT pt)
            ? new PxPoint(pt.X, pt.Y)
            : fallback;
    }

    private PxRect? GetForegroundWindowRectPx()
    {
        WindowSnapshot? fg = _host?.Windows.Current.ForegroundWindow;
        return fg is { BoundsPx.IsEmpty: false } ? fg.BoundsPx : null;
    }

    private IReadOnlyList<TrayItemSpec> BuildTrayItems()
    {
        if (_host is null)
        {
            return Array.Empty<TrayItemSpec>();
        }

        VfxSettings vfx = _host.Settings.Vfx;
        HotkeySettings hk = _host.Settings.Hotkeys;

        var children = new List<TrayItemSpec>
        {
            new(
                Id: "vfx.trigger.kamehameha",
                Label: "에네르기파 발사",
                Kind: TrayItemKind.Action,
                ShortcutHint: hk.VfxPreset2,
                IsEnabled: vfx.Enabled,
                OnClick: () => TriggerQuickMenuPreset(2, "dbz.kamehameha")),
            new(
                Id: "vfx.trigger.ssj",
                Label: "초사이어인 변신 번개",
                Kind: TrayItemKind.Action,
                IsEnabled: vfx.Enabled,
                OnClick: () => TriggerQuickMenuPreset(null, "dbz.ssj_transform")),
            new(
                Id: "vfx.trigger.spear",
                Label: "뇌창 폭발",
                Kind: TrayItemKind.Action,
                ShortcutHint: hk.VfxPreset1,
                IsEnabled: vfx.Enabled,
                OnClick: () => TriggerQuickMenuPreset(1, "aot.thunder_spear")),
            new(
                Id: "vfx.trigger.slash",
                Label: "리바이 360° 참격",
                Kind: TrayItemKind.Action,
                ShortcutHint: hk.VfxPreset3,
                IsEnabled: vfx.Enabled,
                OnClick: () => TriggerQuickMenuPreset(3, "aot.levi_slash_combo")),
            new(
                Id: "vfx.wc.submenu",
                Label: "워크래프트 보스 이벤트",
                Kind: TrayItemKind.Submenu,
                IsEnabled: vfx.Enabled,
                Children: new[]
                {
                    new TrayItemSpec(
                        Id: "vfx.wc.deep_breath",
                        Label: "오닉시아 깊은 숨결",
                        Kind: TrayItemKind.Action,
                        IsEnabled: vfx.Enabled,
                        OnClick: () => TriggerQuickMenuPreset(null, "wc.deep_breath")),
                    new TrayItemSpec(
                        Id: "vfx.wc.cataclysm",
                        Label: "데스윙 대격변 균열",
                        Kind: TrayItemKind.Action,
                        IsEnabled: vfx.Enabled,
                        OnClick: () => TriggerQuickMenuPreset(null, "wc.cataclysm")),
                    new TrayItemSpec(
                        Id: "vfx.wc.metamorphosis",
                        Label: "일리단 탈태 쌍날 참격",
                        Kind: TrayItemKind.Action,
                        IsEnabled: vfx.Enabled,
                        OnClick: () => TriggerQuickMenuPreset(null, "wc.metamorphosis")),
                    new TrayItemSpec(
                        Id: "vfx.wc.dark_arrows",
                        Label: "실바나스 어둠의 화살 비",
                        Kind: TrayItemKind.Action,
                        IsEnabled: vfx.Enabled,
                        OnClick: () => TriggerQuickMenuPreset(null, "wc.dark_arrows"))
                }),
            TrayItemSpec.Separator("vfx.sep1"),
            new(
                Id: "vfx.toggle.enabled",
                Label: "시네마틱 VFX 활성화",
                Kind: TrayItemKind.Toggle,
                IsChecked: vfx.Enabled,
                OnClick: ToggleVfxEnabled),
            new(
                Id: "vfx.toggle.keychord",
                Label: "키보드 단축키 반응 (Ctrl+S / Ctrl+Z×5)",
                Kind: TrayItemKind.Toggle,
                IsChecked: vfx.EnableKeyChordHook && vfx.KeyboardTriggersEnabled,
                IsEnabled: vfx.Enabled,
                OnClick: ToggleKeyChordHook),
            new(
                Id: "vfx.toggle.windowclose",
                Label: "창 닫힘 이펙트",
                Kind: TrayItemKind.Toggle,
                IsChecked: vfx.EnableWindowCloseVfx,
                IsEnabled: vfx.Enabled,
                OnClick: ToggleWindowCloseVfx),
            new(
                Id: "vfx.toggle.audiobeat",
                Label: "음악 비트 감지 (WASAPI)",
                Kind: TrayItemKind.Toggle,
                IsChecked: vfx.EnableAudioBeatVfx || vfx.WasapiBeatEnabled,
                IsEnabled: vfx.Enabled,
                OnClick: ToggleAudioBeatVfx),
            new(
                Id: "vfx.toggle.reduceflash",
                Label: "눈부심 완화 (Reduce Flashing)",
                Kind: TrayItemKind.Toggle,
                IsChecked: vfx.ReduceFlashing,
                OnClick: ToggleReduceFlashing),
            TrayItemSpec.Separator("vfx.sep2"),
            new(
                Id: "vfx.action.openRules",
                Label: "VFX 규칙 폴더 열기",
                Kind: TrayItemKind.Action,
                OnClick: OpenVfxRulesFolder)
        };

        return new[]
        {
            new TrayItemSpec(
                Id: "vfx.submenu",
                Label: "시네마틱 VFX (Stage 3)",
                Kind: TrayItemKind.Submenu,
                Children: children)
        };
    }

    private void ToggleVfxEnabled()
    {
        if (_host is null) return;
        _host.Settings.Vfx.Enabled = !_host.Settings.Vfx.Enabled;
        ApplySettingsMutation();
    }

    private void ToggleKeyChordHook()
    {
        if (_host is null) return;
        bool next = !(_host.Settings.Vfx.EnableKeyChordHook && _host.Settings.Vfx.KeyboardTriggersEnabled);
        _host.Settings.Vfx.EnableKeyChordHook = next;
        _host.Settings.Vfx.KeyboardTriggersEnabled = next;
        ApplySettingsMutation();
    }

    private void ToggleWindowCloseVfx()
    {
        if (_host is null) return;
        _host.Settings.Vfx.EnableWindowCloseVfx = !_host.Settings.Vfx.EnableWindowCloseVfx;
        ApplySettingsMutation();
    }

    private void ToggleAudioBeatVfx()
    {
        if (_host is null) return;
        bool next = !(_host.Settings.Vfx.EnableAudioBeatVfx || _host.Settings.Vfx.WasapiBeatEnabled);
        _host.Settings.Vfx.EnableAudioBeatVfx = next;
        _host.Settings.Vfx.WasapiBeatEnabled = next;
        ApplySettingsMutation();
    }

    private void ToggleReduceFlashing()
    {
        if (_host is null) return;
        _host.Settings.Vfx.ReduceFlashing = !_host.Settings.Vfx.ReduceFlashing;
        ApplySettingsMutation();
    }

    private void ApplySettingsMutation()
    {
        if (_host is null)
        {
            return;
        }

        _engine.UpdateSettings(_host.Settings.Vfx);
        if (_host.Vfx is VfxBus bus)
        {
            bus.UpdateSettings(_host.Settings.Vfx);
        }

        _host.SaveSettings();
        SyncRuntimeMonitors();
        _host.Tray.RequestRebuild();
    }

    private void OpenVfxRulesFolder()
    {
        if (_host is null)
        {
            return;
        }

        try
        {
            string rulesPath = ResolveUserRulesPath(_host.Settings.Vfx);
            string? folder = Path.GetDirectoryName(rulesPath);
            if (string.IsNullOrWhiteSpace(folder))
            {
                folder = Log.RoamingDataDir;
            }

            Directory.CreateDirectory(folder);

            // Seed editable vfx_rules.json from embedded defaults if it doesn't exist yet.
            if (!File.Exists(rulesPath) && _resources.Exists("vfx_rules.default.json"))
            {
                File.WriteAllText(rulesPath, _resources.ReadAllText("vfx_rules.default.json"));
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = folder,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Log.Warn($"OpenVfxRulesFolder failed: {ex.Message}");
        }
    }

    private static string ResolveUserRulesPath(VfxSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.RulesPath))
        {
            return settings.RulesPath.Trim();
        }

        return Path.Combine(Log.RoamingDataDir, "vfx_rules.json");
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Stop();
        _disposed = true;
        _keyObserver?.Dispose();
        _audioMonitor?.Dispose();
    }
}
