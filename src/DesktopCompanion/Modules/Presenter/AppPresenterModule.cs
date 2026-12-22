using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using DesktopCompanion.Core.Assistant;
using DesktopCompanion.Core.Assistant.Llm;
using DesktopCompanion.Core.Assistant.Secrets;
using DesktopCompanion.Core.Config;
using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Core.Presenter;
using DesktopCompanion.Modules.Assistant;
using DesktopCompanion.Modules.Physics;
using DesktopCompanion.Overlay;
using DesktopCompanion.Shell;
using WpfClipboard = System.Windows.Clipboard;

namespace DesktopCompanion.Modules.Presenter;

/// <summary>
/// Stage 5 App-Aware Presenter / Explainer Character module: tracks foreground watched apps
/// (PowerPoint, VS Code, Excel, Browsers), extracts live PowerPoint slides and speaker notes via
/// zero-PIA late-bound COM with UI Automation fallback, docks the character unobtrusively, emits
/// Stage 5 highlight pulses, displays cached briefings in a clickable SpeechBubbleWindow, acquires
/// PresentationPresenter lease during PowerPoint Slide Show, and offers optional SAPI5 TTS with BGM ducking.
/// </summary>
internal sealed class AppPresenterModule : ICompanionModule
{
    public const string Id = "stage5AppPresenter";

    private const string TraySectionId = "stage5AppPresenter";
    private const string HotkeyExplainId = "stage5.explainActiveApp";
    private const string HotkeyToggleTtsId = "stage5.toggleTts";
    private const double RepositionThresholdPx = 2.0;

    private static readonly HttpClient SharedHttp = new() { Timeout = Timeout.InfiniteTimeSpan };

    private readonly OverlayHost _overlay;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _pptPollTimer;
    private readonly DispatcherTimer _bubbleTickTimer;
    private readonly StaComRunner _sta = new("DesktopCompanion.PresenterSta");
    private readonly SapiTtsService _tts;

    private ICompanionHost? _host;
    private ISecretStore? _secrets;
    private LlmProviderFactory? _factory;
    private PresenterEngine? _engine;
    private SpeechBubbleWindow? _bubble;
    private IDisposable? _presentationLease;
    private CancellationTokenSource? _moveCts;
    private WindowSnapshot? _activePptWindow;
    private PxPoint _lastAnchorPx;
    private bool _bubbleHovered;
    private bool _extracting;
    private bool _running;
    private bool _disposed;

    public AppPresenterModule(OverlayHost overlay, Dispatcher dispatcher)
    {
        _overlay = overlay ?? throw new ArgumentNullException(nameof(overlay));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _tts = new SapiTtsService(_sta);

        // Lightweight poll ONLY active while foreground window is PowerPoint (0% idle CPU otherwise).
        _pptPollTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(650)
        };
        _pptPollTimer.Tick += OnPowerPointPollTick;

        _bubbleTickTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        _bubbleTickTimer.Tick += OnBubbleTick;
    }

    public string ModuleId => Id;

    public string DisplayName => "Stage 5: App & PowerPoint Presenter";

    public ModuleNeeds Needs => ModuleNeeds.ForegroundEvents | ModuleNeeds.WindowTracking | ModuleNeeds.Network;

    public void Initialize(ICompanionHost host)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _secrets = new ProtectedFileSecretStore(Path.Combine(Log.LocalDataDir, "secrets"), new DpapiBytesProtector());
        _factory = new LlmProviderFactory(SharedHttp, _secrets);
        _engine = new PresenterEngine(
            () => _host.Settings.Presenter,
            () => _host.Settings.Ai,
            ai => _factory.Resolve(ai),
            () => _host.Settings.Presenter.TtsEnabled);
    }

    public void Start()
    {
        if (_disposed || _running || _host is null || _engine is null)
        {
            return;
        }

        _running = true;
        _engine.ViewChanged += OnViewChanged;
        _engine.SpeakRequested += OnSpeakRequested;
        _engine.StopSpeechRequested += OnStopSpeechRequested;
        _engine.CopyRequested += OnCopyRequested;

        _host.Windows.ForegroundWindowChanged += OnForegroundWindowChanged;
        _host.Suppression.StateChanged += OnSuppressionChanged;

        HotkeySettings hk = _host.Settings.Hotkeys;
        _host.Hotkeys.Register(HotkeyExplainId, hk.ExplainActiveApp, () => _ = ExplainForegroundAsync(isAutoTrigger: false));
        _host.Hotkeys.Register(HotkeyToggleTtsId, hk.ToggleTts, ToggleTts);
        _host.Tray.RegisterSection(TraySectionId, 50, BuildTrayItems);

        SyncForegroundWindow(_host.Windows.Current.ForegroundWindow);
    }

    public void Stop()
    {
        if (!_running)
        {
            return;
        }

        _running = false;
        _pptPollTimer.Stop();
        _bubbleTickTimer.Stop();
        _activePptWindow = null;

        CancelMove();
        ReleasePresentationLease();
        _tts.Stop();

        if (_engine is not null)
        {
            _engine.Dismiss();
            _engine.ViewChanged -= OnViewChanged;
            _engine.SpeakRequested -= OnSpeakRequested;
            _engine.StopSpeechRequested -= OnStopSpeechRequested;
            _engine.CopyRequested -= OnCopyRequested;
        }

        if (_host is not null)
        {
            _host.Windows.ForegroundWindowChanged -= OnForegroundWindowChanged;
            _host.Suppression.StateChanged -= OnSuppressionChanged;
            _host.Hotkeys.Unregister(HotkeyExplainId);
            _host.Hotkeys.Unregister(HotkeyToggleTtsId);
            _host.Tray.UnregisterSection(TraySectionId);
        }

        ClearCharacterPose();
        _bubble?.Hide();
    }

    public void OnSettingsChanged(CompanionSettings settings)
    {
        if (!_running)
        {
            return;
        }

        _host?.Tray.RequestRebuild();
        if (!settings.Presenter.Enabled)
        {
            DismissBubble();
            ReleasePresentationLease();
        }
    }

    /// <summary>Dismisses the presenter speech bubble and stops TTS (invoked by shared Ctrl+Alt+X hotkey).</summary>
    public void DismissBubble()
    {
        _tts.Stop();
        _engine?.Dismiss();
        _bubble?.Hide();
        ClearCharacterPose();
    }

    private void OnForegroundWindowChanged(WindowSnapshot? window)
    {
        if (!_running || _disposed)
        {
            return;
        }

        SyncForegroundWindow(window);
    }

    private void SyncForegroundWindow(WindowSnapshot? window)
    {
        if (_host is null)
        {
            return;
        }

        PresenterSettings ps = _host.Settings.Presenter;
        AppCategory category = AppCategoryClassifier.Classify(window, ps, out PresentationModeKind pptMode);

        if (category == AppCategory.PowerPoint && window is not null)
        {
            _activePptWindow = window;
            if (pptMode == PresentationModeKind.SlideShow && ps.Enabled && _host.Suppression.State != SuppressionState.Dormant)
            {
                AcquirePresentationLease();
            }
            else
            {
                ReleasePresentationLease();
            }

            if (ps.Enabled && ps.AutoBriefOnSlideChange && !_pptPollTimer.IsEnabled)
            {
                _pptPollTimer.Start();
            }
            else if (!ps.Enabled || !ps.AutoBriefOnSlideChange)
            {
                _pptPollTimer.Stop();
            }

            if (ps.Enabled && (ps.AutoBriefOnSlideChange && pptMode == PresentationModeKind.SlideShow || ps.AutoBriefOnAppSwitch))
            {
                _ = ExplainWindowAsync(window, category, pptMode, isAutoTrigger: true);
            }

            return;
        }

        _activePptWindow = null;
        _pptPollTimer.Stop();
        ReleasePresentationLease();

        if (category != AppCategory.Unknown && window is not null && ps.Enabled && ps.AutoBriefOnAppSwitch)
        {
            _ = ExplainWindowAsync(window, category, PresentationModeKind.None, isAutoTrigger: true);
        }
    }

    private void OnPowerPointPollTick(object? sender, EventArgs e)
    {
        if (!_running || _disposed || _extracting || _host is null || _activePptWindow is null)
        {
            return;
        }

        PresenterSettings ps = _host.Settings.Presenter;
        if (!ps.Enabled || !ps.AutoBriefOnSlideChange || _host.Suppression.State == SuppressionState.Dormant)
        {
            return;
        }

        WindowSnapshot fg = _host.Windows.Current.ForegroundWindow ?? _activePptWindow;
        AppCategory cat = AppCategoryClassifier.Classify(fg, ps, out PresentationModeKind pptMode);
        if (cat != AppCategory.PowerPoint)
        {
            _activePptWindow = null;
            _pptPollTimer.Stop();
            ReleasePresentationLease();
            return;
        }

        _ = ExplainWindowAsync(fg, cat, pptMode, isAutoTrigger: true);
    }

    private async Task ExplainForegroundAsync(bool isAutoTrigger)
    {
        if (!_running || _disposed || _host is null || _engine is null)
        {
            return;
        }

        if (!_host.Settings.Presenter.Enabled)
        {
            return;
        }

        WindowSnapshot? fg = _host.Windows.Current.ForegroundWindow;
        if (fg is null)
        {
            return;
        }

        // Manual Ctrl+Alt+E explains even if the app isn't listed in WatchedApps; classify gently.
        AppCategory cat = AppCategoryClassifier.Classify(fg, _host.Settings.Presenter, out PresentationModeKind pptMode);
        if (cat == AppCategory.Unknown)
        {
            if (AppCategoryClassifier.IsPowerPointWindow(fg))
            {
                cat = AppCategory.PowerPoint;
                pptMode = AppCategoryClassifier.IsPowerPointSlideShow(fg)
                    ? PresentationModeKind.SlideShow
                    : PresentationModeKind.Editing;
            }
            else if (fg.ProcessName.Equals("desktopcompanion", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }

        if (pptMode == PresentationModeKind.SlideShow)
        {
            AcquirePresentationLease();
        }

        await ExplainWindowAsync(fg, cat, pptMode, isAutoTrigger);
    }

    private async Task ExplainWindowAsync(WindowSnapshot window, AppCategory category, PresentationModeKind pptMode, bool isAutoTrigger)
    {
        if (!_running || _disposed || _extracting || _host is null || _engine is null)
        {
            return;
        }

        if (_host.Suppression.State == SuppressionState.Dormant)
        {
            return;
        }

        _extracting = true;
        try
        {
            PresenterSettings ps = _host.Settings.Presenter;
            AppContextSnapshot? ctx = null;

            if (category == AppCategory.PowerPoint && ps.EnableComPptExtraction)
            {
                ctx = await _sta.RunAsync(
                    () => PowerPointComExtractor.TryExtract(window, pptMode),
                    TimeSpan.FromMilliseconds(950));
            }

            if (ctx is null && ps.EnableUiAutomationFallback)
            {
                ctx = await _sta.RunAsync(
                    () => UiAutomationContextExtractor.TryExtract(window, category, pptMode),
                    TimeSpan.FromMilliseconds(600));
            }

            ctx ??= AppContextSnapshot.Create(
                category: category,
                processName: window.ProcessName,
                className: window.ClassName,
                windowTitle: window.Title,
                windowBoundsPx: window.BoundsPx,
                pptMode: pptMode);

            if (!_running || _disposed)
            {
                return;
            }

            // Skip auto-trigger if identical slide/window content is already visible.
            if (isAutoTrigger &&
                _engine.IsVisible &&
                _engine.LastContext is not null &&
                string.Equals(_engine.LastContext.ContentHash, ctx.ContentHash, StringComparison.Ordinal))
            {
                return;
            }

            if (!isAutoTrigger || !_engine.IsVisible || _engine.LastContext?.SlideIndex != ctx.SlideIndex)
            {
                ChoreographCharacter(ctx, ps);
            }

            await _engine.ExplainAsync(ctx, isAutoTrigger);
        }
        catch (Exception ex)
        {
            Log.Warn($"Presenter ExplainWindowAsync failed: {ex.Message}");
        }
        finally
        {
            _extracting = false;
        }
    }

    private void ChoreographCharacter(AppContextSnapshot ctx, PresenterSettings ps)
    {
        if (_host is null || _host.Suppression.State is SuppressionState.Dormant or SuppressionState.PresentationGhost)
        {
            return;
        }

        MonitorInfo mon = _host.Overlay.GetMonitorAt(ctx.WindowBoundsPx.IsEmpty ? PxPoint.Zero : ctx.WindowBoundsPx.Center);

        if (ps.HighlightActiveWindow)
        {
            PxRect highlight = PresenterPlacementMath.ComputeHighlightRectPx(ctx, mon);
            _host.Vfx.Emit(VfxEvent.HighlightPulse(highlight, source: "stage5", accentArgb: 0xFFFFD54Fu, durationSec: 0.8));
        }

        if (_host.Characters.Primary is CharacterAgent agent && !agent.IsBeingDragged)
        {
            PxPoint dockPx = PresenterPlacementMath.ComputeDockPositionPx(ctx, mon);
            MoveStyle style = agent.SkinId.StartsWith("aot", StringComparison.OrdinalIgnoreCase)
                ? MoveStyle.OdmWireZip
                : MoveStyle.Teleport;

            CancelMove();
            _moveCts = new CancellationTokenSource();
            _ = agent.MoveToAsync(dockPx, style, CharacterIntent.Point, _moveCts.Token);
            agent.TryPlayAssistantPose(CharacterIntent.Point, 4.0);
        }
    }

    private void OnViewChanged(AssistantBubbleView view)
    {
        if (!view.IsVisible)
        {
            _bubbleTickTimer.Stop();
            _bubble?.Hide();
            ClearCharacterPose();
            return;
        }

        SpeechBubbleWindow bubble = EnsureBubble();
        bubble.Render(view);

        if (!IsSuppressed())
        {
            if (!bubble.IsVisible)
            {
                bubble.Show();
            }

            Reposition(force: true);
            if (!_bubbleTickTimer.IsEnabled)
            {
                _bubbleTickTimer.Start();
            }
        }
    }

    private void OnSpeakRequested(string text)
    {
        if (_host is null || string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        PresenterSettings ps = _host.Settings.Presenter;
        _tts.Speak(text, ps.TtsRate, ps.TtsVolume);

        if (ps.DuckBgmOnTts)
        {
            double estSec = Math.Clamp(text.Length * 0.085, 2.0, 20.0);
            _host.Audio.DuckBgm(ps.TtsDuckFactor, estSec);
        }
    }

    private void OnStopSpeechRequested()
    {
        _tts.Stop();
    }

    private void OnCopyRequested(string text)
    {
        try
        {
            WpfClipboard.SetText(text);
            _bubble?.FlashCopied();
        }
        catch
        {
        }
    }

    private SpeechBubbleWindow EnsureBubble()
    {
        if (_bubble is not null)
        {
            return _bubble;
        }

        var bubble = new SpeechBubbleWindow();
        _overlay.ApplyInteractiveWindowPolicy(bubble);
        bubble.ButtonPressed += id => _ = PressButtonAsync(id);
        bubble.HoverChanged += hovered => _bubbleHovered = hovered;
        bubble.LayoutInvalidated += () => _dispatcher.BeginInvoke(() => Reposition(force: true), DispatcherPriority.Background);
        _bubble = bubble;
        return bubble;
    }

    private async Task PressButtonAsync(string id)
    {
        if (_engine is null)
        {
            return;
        }

        try
        {
            await _engine.HandleButtonAsync(id);
        }
        catch (Exception ex)
        {
            Log.Warn($"Presenter button '{id}' failed: {ex.Message}");
        }
    }

    private void OnBubbleTick(object? sender, EventArgs e)
    {
        if (_bubble is { IsVisible: true } && !_bubbleHovered)
        {
            Reposition(force: false);
        }
    }

    private void Reposition(bool force)
    {
        if (_bubble is null || _host is null)
        {
            return;
        }

        PxPoint anchor = ResolveAnchorPx();
        if (!force && anchor.DistanceTo(_lastAnchorPx) < RepositionThresholdPx)
        {
            return;
        }

        _lastAnchorPx = anchor;
        MonitorInfo monitor = _host.Overlay.GetMonitorAt(anchor);
        double scale = monitor.Scale > 0.0 ? monitor.Scale : 1.0;
        double heightDip = _bubble.MeasureHeightDip();
        BubblePlacement placement = BubbleLayout.Place(
            anchor,
            SpeechBubbleWindow.BubbleWidthDip * scale,
            heightDip * scale,
            monitor.WorkAreaPx,
            gapPx: 4 * scale,
            marginPx: 8 * scale,
            tailInsetPx: 22 * scale);
        _bubble.ApplyPlacement(placement, scale);
    }

    private PxPoint ResolveAnchorPx()
    {
        ICharacterController? primary = _host?.Characters.Primary;
        if (primary is not null)
        {
            return primary.SpeechAnchorPx;
        }

        MonitorInfo? main = _host?.Overlay.Monitors.FirstOrDefault(m => m.IsPrimary) ?? _host?.Overlay.Monitors.FirstOrDefault();
        PxRect work = main?.WorkAreaPx ?? PxRect.FromXYWH(0, 0, 1280, 720);
        return new PxPoint(work.Right - 200, work.Bottom - 40);
    }

    private void AcquirePresentationLease()
    {
        if (_host is null || _presentationLease is not null)
        {
            return;
        }

        _presentationLease = _host.Suppression.AcquirePresentationMode(Id, PresentationPolicy.PresenterActive);
    }

    private void ReleasePresentationLease()
    {
        IDisposable? lease = _presentationLease;
        _presentationLease = null;
        lease?.Dispose();
    }

    private void OnSuppressionChanged(SuppressionState state)
    {
        if (state == SuppressionState.Dormant)
        {
            _tts.Stop();
            ReleasePresentationLease();
            _bubble?.Hide();
            return;
        }

        if (_bubble is not null && _engine is not null)
        {
            if (IsSuppressed())
            {
                _bubble.Hide();
            }
            else if (_engine.IsVisible)
            {
                _bubble.Show();
                Reposition(force: true);
            }
        }
    }

    private bool IsSuppressed() =>
        _host is not null &&
        _host.Suppression.State is not (SuppressionState.Active or SuppressionState.PresentationPresenter);

    private void ClearCharacterPose()
    {
        if (_host?.Characters.Primary is CharacterAgent agent)
        {
            agent.ClearAssistantPose();
        }
    }

    private void CancelMove()
    {
        CancellationTokenSource? prev = _moveCts;
        _moveCts = null;
        if (prev is null)
        {
            return;
        }

        try
        {
            prev.Cancel();
            prev.Dispose();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void ToggleTts()
    {
        if (_host is null) return;
        bool next = !_host.Settings.Presenter.TtsEnabled;
        _host.Settings.Presenter.TtsEnabled = next;
        if (!next)
        {
            _tts.Stop();
            _engine?.SetTtsSpeaking(false);
        }

        _host.SaveSettings();
        _host.Tray.RequestRebuild();
    }

    private IReadOnlyList<TrayItemSpec> BuildTrayItems()
    {
        if (_host is null)
        {
            return Array.Empty<TrayItemSpec>();
        }

        PresenterSettings ps = _host.Settings.Presenter;
        HotkeySettings hk = _host.Settings.Hotkeys;

        var children = new List<TrayItemSpec>
        {
            new("presenter.explain", "현재 창 / PPT 슬라이드 해설", TrayItemKind.Action, ShortcutHint: hk.ExplainActiveApp, OnClick: () => _ = ExplainForegroundAsync(isAutoTrigger: false)),
            new("presenter.dismiss", "말풍선 닫기", TrayItemKind.Action, ShortcutHint: hk.DismissBubble, OnClick: DismissBubble),
            TrayItemSpec.Separator("presenter.sep1"),
            new("presenter.autoSlide", "PPT 슬라이드 전환 시 자동 브리핑", TrayItemKind.Toggle, IsChecked: ps.AutoBriefOnSlideChange, OnClick: () =>
            {
                ps.AutoBriefOnSlideChange = !ps.AutoBriefOnSlideChange;
                _host.SaveSettings();
                SyncForegroundWindow(_host.Windows.Current.ForegroundWindow);
                _host.Tray.RequestRebuild();
            }),
            new("presenter.autoApp", "앱 전환 시 자동 해설 (VS Code/Excel/브라우저)", TrayItemKind.Toggle, IsChecked: ps.AutoBriefOnAppSwitch, OnClick: () =>
            {
                ps.AutoBriefOnAppSwitch = !ps.AutoBriefOnAppSwitch;
                _host.SaveSettings();
                _host.Tray.RequestRebuild();
            }),
            new("presenter.highlight", "창/슬라이드 하이라이트 이펙트", TrayItemKind.Toggle, IsChecked: ps.HighlightActiveWindow, OnClick: () =>
            {
                ps.HighlightActiveWindow = !ps.HighlightActiveWindow;
                _host.SaveSettings();
                _host.Tray.RequestRebuild();
            }),
            new("presenter.tts", "음성 읽기 (TTS)", TrayItemKind.Toggle, ShortcutHint: hk.ToggleTts, IsChecked: ps.TtsEnabled, OnClick: ToggleTts),
            new("presenter.duck", "TTS 시 BGM 볼륨 자동 낮춤", TrayItemKind.Toggle, IsChecked: ps.DuckBgmOnTts, OnClick: () =>
            {
                ps.DuckBgmOnTts = !ps.DuckBgmOnTts;
                _host.SaveSettings();
                _host.Tray.RequestRebuild();
            })
        };

        return new[]
        {
            new TrayItemSpec(
                Id: "presenter.submenu",
                Label: "발표 / 앱 해설 도우미 (Stage 5)",
                Kind: TrayItemKind.Submenu,
                Children: children)
        };
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Stop();
        _disposed = true;
        _pptPollTimer.Tick -= OnPowerPointPollTick;
        _bubbleTickTimer.Tick -= OnBubbleTick;
        _bubble?.Close();
        _bubble = null;
        _tts.Dispose();
        _sta.Dispose();
    }
}
