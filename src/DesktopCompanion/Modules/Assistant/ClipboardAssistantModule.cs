using System.IO;
using System.Net.Http;
using System.Windows.Threading;
using DesktopCompanion.Core.Assistant;
using DesktopCompanion.Core.Assistant.Llm;
using DesktopCompanion.Core.Assistant.Secrets;
using DesktopCompanion.Core.Config;
using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Modules.Physics;
using DesktopCompanion.Overlay;
using DesktopCompanion.Shell;

namespace DesktopCompanion.Modules.Assistant;

/// <summary>
/// Stage 4 AI clipboard assistant: watches the clipboard (opt-in auto mode) or answers Ctrl+Alt+A, shows a
/// clickable speech bubble above the primary character, sends the chosen quick action to the configured LLM,
/// and keeps API keys in a DPAPI-encrypted store. Contributes the "AI 클립보드 비서" tray submenu.
/// </summary>
internal sealed class ClipboardAssistantModule : ICompanionModule
{
    public const string Id = "stage4ClipboardAssistant";

    private const string TraySectionId = "stage4ClipboardAssistant";
    private const string HotkeyAskId = "stage4.askClipboard";
    private const double RepositionThresholdPx = 2.0;

    // One shared client for the app lifetime; per-request timeouts live in the providers.
    private static readonly HttpClient SharedHttp = new() { Timeout = Timeout.InfiniteTimeSpan };

    private readonly OverlayHost _overlay;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _tick;

    private ICompanionHost? _host;
    private ISecretStore? _secrets;
    private LlmProviderFactory? _factory;
    private ClipboardAssistantEngine? _engine;
    private ClipboardMonitor? _monitor;
    private SpeechBubbleWindow? _bubble;
    private AssistantSettingsWindow? _settingsWindow;
    private PxPoint _lastAnchorPx;
    private bool _running;
    private bool _disposed;

    public ClipboardAssistantModule(OverlayHost overlay, Dispatcher dispatcher)
    {
        _overlay = overlay ?? throw new ArgumentNullException(nameof(overlay));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _tick = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = TimeSpan.FromMilliseconds(250) };
        _tick.Tick += OnTick;
    }

    public string ModuleId => Id;

    public string DisplayName => "Stage 4: AI Clipboard Assistant";

    public ModuleNeeds Needs => ModuleNeeds.Clipboard | ModuleNeeds.Network;

    public void Initialize(ICompanionHost host)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _secrets = new ProtectedFileSecretStore(Path.Combine(Log.LocalDataDir, "secrets"), new DpapiBytesProtector());
        _factory = new LlmProviderFactory(SharedHttp, _secrets);
        _engine = new ClipboardAssistantEngine(() => _host.Settings.Ai, s => _factory.Resolve(s));
        _monitor = new ClipboardMonitor(host.Overlay, _dispatcher);
    }

    public void Start()
    {
        if (_disposed || _running || _host is null || _engine is null || _monitor is null)
        {
            return;
        }

        _running = true;
        _engine.ViewChanged += OnViewChanged;
        _engine.CommandRequested += OnCommandRequested;
        _monitor.TextCopied += OnTextCopied;
        _monitor.Start();
        _host.Suppression.StateChanged += OnSuppressionChanged;

        HotkeySettings hk = _host.Settings.Hotkeys;
        _host.Hotkeys.Register(HotkeyAskId, hk.AskClipboard, AskClipboardNow);
        _host.Tray.RegisterSection(TraySectionId, 45, BuildTrayItems);
        _tick.Start();

        if (LlmProviderIds.Normalize(_host.Settings.Ai.Provider) == LlmProviderIds.None)
        {
            _engine.ShowNotice(
                "AI 클립보드 비서가 켜졌어요",
                $"{hk.AskClipboard}로 복사한 글을 물어볼 수 있어요. 먼저 트레이 메뉴의 'AI 비서 설정…'에서 공급자와 키를 넣어 주세요.");
        }
    }

    public void Stop()
    {
        if (!_running)
        {
            return;
        }

        _running = false;
        _tick.Stop();
        _engine?.Dismiss();

        if (_engine is not null)
        {
            _engine.ViewChanged -= OnViewChanged;
            _engine.CommandRequested -= OnCommandRequested;
        }

        if (_monitor is not null)
        {
            _monitor.TextCopied -= OnTextCopied;
            _monitor.Stop();
        }

        if (_host is not null)
        {
            _host.Suppression.StateChanged -= OnSuppressionChanged;
            _host.Hotkeys.Unregister(HotkeyAskId);
            _host.Tray.UnregisterSection(TraySectionId);
        }

        ClearCharacterPose();
        _bubble?.Hide();
    }

    /// <summary>Dismisses the clipboard assistant speech bubble (invoked by shared Ctrl+Alt+X hotkey).</summary>
    public void DismissBubble()
    {
        _engine?.Dismiss();
        _bubble?.Hide();
        ClearCharacterPose();
    }

    public void OnSettingsChanged(CompanionSettings settings)
    {
        if (_running)
        {
            _host?.Tray.RequestRebuild();
        }
    }

    private void OnTextCopied(string text)
    {
        if (_running && !IsSuppressed())
        {
            _engine?.OnClipboardText(text, ClipboardTrigger.ClipboardChanged);
        }
    }

    private void AskClipboardNow()
    {
        if (!_running || _engine is null || _monitor is null || IsSuppressed())
        {
            return;
        }

        string? text = _monitor.ReadTextNow(out bool isPrivate);
        if (isPrivate)
        {
            _engine.ShowNotice("읽지 않았어요", "비밀번호 관리자처럼 '기록하지 말라'고 표시된 내용이라 열어 보지 않았어요.");
            return;
        }

        _engine.OnClipboardText(text, ClipboardTrigger.Hotkey);
    }

    private void OnViewChanged(AssistantBubbleView view)
    {
        if (!view.IsVisible)
        {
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
        }

        ApplyCharacterPose(view.Phase);
    }

    private void OnCommandRequested(AssistantCommand command)
    {
        switch (command.Id)
        {
            case AssistantButtonIds.CopyAnswer when !string.IsNullOrEmpty(command.Text):
                if (_monitor?.WriteText(command.Text) == true)
                {
                    _bubble?.FlashCopied();
                }

                break;
            case AssistantButtonIds.OpenSettings:
                OpenSettingsWindow();
                break;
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
        bubble.ButtonPressed += id => _ = PressAsync(id);
        bubble.HoverChanged += hovered => _engine?.SetHovered(hovered);
        bubble.LayoutInvalidated += () => _dispatcher.BeginInvoke(() => Reposition(force: true), DispatcherPriority.Background);
        _bubble = bubble;
        return bubble;
    }

    private async Task PressAsync(string id)
    {
        if (_engine is null)
        {
            return;
        }

        try
        {
            await _engine.PressAsync(id);
        }
        catch (Exception ex)
        {
            Log.Error($"Assistant button '{id}' failed.", ex);
        }
    }

    private void OnTick(object? sender, EventArgs e)
    {
        _engine?.Tick();
        if (_bubble is { IsVisible: true })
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
        double scale = monitor.Scale > 0 ? monitor.Scale : 1.0;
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

        // No character on screen (physics module off): bottom-right of the primary work area.
        MonitorInfo? main = _host?.Overlay.Monitors.FirstOrDefault(m => m.IsPrimary) ?? _host?.Overlay.Monitors.FirstOrDefault();
        PxRect work = main?.WorkAreaPx ?? PxRect.FromXYWH(0, 0, 1280, 720);
        return new PxPoint(work.Right - 200, work.Bottom - 40);
    }

    private void ApplyCharacterPose(AssistantBubblePhase phase)
    {
        if (_host?.Characters.Primary is not CharacterAgent agent || agent.IsBeingDragged)
        {
            return;
        }

        (CharacterIntent intent, double ttl) = phase switch
        {
            AssistantBubblePhase.Thinking => (CharacterIntent.Think, 60.0),
            AssistantBubblePhase.Answer => (CharacterIntent.Talk, 8.0),
            AssistantBubblePhase.Error => (CharacterIntent.Sweat, 4.0),
            AssistantBubblePhase.Notice => (CharacterIntent.Alert, 3.0),
            _ => (CharacterIntent.Point, 3.0)
        };

        agent.TryPlayAssistantPose(intent, ttl);
    }

    private void ClearCharacterPose()
    {
        if (_host?.Characters.Primary is CharacterAgent agent)
        {
            agent.ClearAssistantPose();
        }
    }

    private void OnSuppressionChanged(SuppressionState state)
    {
        if (_bubble is null || _engine is null)
        {
            return;
        }

        if (IsSuppressed())
        {
            _bubble.Hide();
        }
        else if (_engine.View.IsVisible)
        {
            _bubble.Show();
            Reposition(force: true);
        }
    }

    /// <summary>Fullscreen / game / presentation ghosting hides the bubble; Stage 5 presenter mode keeps it.</summary>
    private bool IsSuppressed() =>
        _host is not null &&
        _host.Suppression.State is not (SuppressionState.Active or SuppressionState.PresentationPresenter);

    private void OpenSettingsWindow()
    {
        if (_host is null || _secrets is null)
        {
            return;
        }

        if (_settingsWindow is not null)
        {
            _settingsWindow.Activate();
            return;
        }

        var window = new AssistantSettingsWindow(_host.Settings.Ai, _secrets, SharedHttp);
        window.Closed += (_, _) =>
        {
            if (window.Saved)
            {
                _host.SaveSettings();
                _host.Tray.RequestRebuild();
            }

            _settingsWindow = null;
        };
        _settingsWindow = window;
        window.Show();
        window.Activate();
    }

    private void ToggleAutoAnalyze()
    {
        if (_host is null)
        {
            return;
        }

        _host.Settings.Ai.AutoAnalyzeClipboard = !_host.Settings.Ai.AutoAnalyzeClipboard;
        _host.SaveSettings();
        _host.Tray.RequestRebuild();
    }

    private IReadOnlyList<TrayItemSpec> BuildTrayItems()
    {
        if (_host is null)
        {
            return Array.Empty<TrayItemSpec>();
        }

        AiSettings ai = _host.Settings.Ai;
        HotkeySettings hk = _host.Settings.Hotkeys;
        string provider = LlmProviderIds.Normalize(ai.Provider);
        string statusLine = provider == LlmProviderIds.None
            ? "공급자: 설정 안 됨"
            : $"공급자: {LlmProviderIds.DisplayName(provider)}{(string.IsNullOrEmpty(ai.Model) ? string.Empty : $" · {ai.Model}")}";

        var children = new List<TrayItemSpec>
        {
            new(Id: "assistant.status", Label: statusLine, Kind: TrayItemKind.Action, IsEnabled: false),
            TrayItemSpec.Separator("assistant.sep1"),
            new(Id: "assistant.ask", Label: "지금 클립보드 물어보기", Kind: TrayItemKind.Action, ShortcutHint: hk.AskClipboard, OnClick: AskClipboardNow),
            new(Id: "assistant.auto", Label: "복사할 때 자동으로 말풍선", Kind: TrayItemKind.Toggle, IsChecked: ai.AutoAnalyzeClipboard, OnClick: ToggleAutoAnalyze),
            new(Id: "assistant.dismiss", Label: "말풍선 닫기", Kind: TrayItemKind.Action, ShortcutHint: hk.DismissBubble, OnClick: () => _engine?.Dismiss()),
            TrayItemSpec.Separator("assistant.sep2"),
            new(Id: "assistant.settings", Label: "AI 비서 설정…", Kind: TrayItemKind.Action, OnClick: OpenSettingsWindow)
        };

        return new[]
        {
            new TrayItemSpec(
                Id: "assistant.submenu",
                Label: "AI 클립보드 비서 (Stage 4)",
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
        _tick.Tick -= OnTick;
        _monitor?.Dispose();
        _settingsWindow?.Close();
        _bubble?.Close();
        _bubble = null;
    }
}
