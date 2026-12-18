using System.Windows.Threading;
using DesktopCompanion.Core.Ambient;
using DesktopCompanion.Core.Config;
using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Modules.Physics;
using DesktopCompanion.Modules.Weather;

namespace DesktopCompanion.Modules.Ambient;

/// <summary>
/// Stage 2 System Ambient module: runs 1Hz telemetry monitoring via <see cref="SystemMonitor"/>,
/// evaluates <see cref="AmbientDirector"/> reactions against live weather + system alerts,
/// dispatches skin-aware VFX/SFX, displays zero-shader vector badges on <c>CharacterFxWindow</c>,
/// plays brief non-disruptive character poses (never overriding UserDrag), and contributes the
/// "시스템 상태 &amp; 반응 (Ambient)" tray submenu.
/// </summary>
internal sealed class AmbientModule : ICompanionModule
{
    private const string TraySectionId = "stage2Ambient";
    private const double TrayStatsRefreshMinSec = 15.0;

    private readonly WeatherModule _weatherModule;
    private readonly SystemMonitor _systemMonitor;

    private ICompanionHost? _host;
    private AmbientDirector _director = new();
    private DateTimeOffset _lastTrayStatsRebuildUtc = DateTimeOffset.MinValue;
    private int _lastTrayCpu = -1;
    private int _lastTrayRam = -1;
    private int _lastTrayBattery = -2;
    private bool _lastTrayOnAc = true;
    private bool _running;
    private bool _disposed;

    public string ModuleId => "stage2Ambient";

    public string DisplayName => "Stage 2: System Ambient";

    public ModuleNeeds Needs => ModuleNeeds.None;

    public SystemMetrics CurrentMetrics => _systemMonitor.CurrentMetrics;

    /// <summary>
    /// Edge-triggered system telemetry alerts (e.g. CpuHigh, AcConnected) emitted for Stage 3 VFX rules.
    /// </summary>
    public event Action<SystemAlert>? SystemAlertRaised;

    public AmbientModule(WeatherModule weatherModule, Dispatcher uiDispatcher)
    {
        _weatherModule = weatherModule ?? throw new ArgumentNullException(nameof(weatherModule));
        _systemMonitor = new SystemMonitor(uiDispatcher ?? throw new ArgumentNullException(nameof(uiDispatcher)));
    }

    public void Initialize(ICompanionHost host)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _director = new AmbientDirector(_host.Settings.Ambient);
    }

    public void Start()
    {
        if (_disposed || _running || _host is null)
        {
            return;
        }

        _running = true;
        _director.ApplySettings(_host.Settings.Ambient);

        _systemMonitor.Sampled += OnMetricsSampled;
        _weatherModule.LightningStruck += OnLightningStruck;
        _host.Suppression.StateChanged += OnSuppressionChanged;
        _host.Tray.RegisterSection(TraySectionId, 35, BuildTrayItems);

        bool dormant = _host.Suppression.State == SuppressionState.Dormant;
        _systemMonitor.SetPaused(dormant);
        _systemMonitor.Start();
    }

    public void Stop()
    {
        if (!_running)
        {
            return;
        }

        _running = false;
        _systemMonitor.Stop();
        _systemMonitor.Sampled -= OnMetricsSampled;
        _weatherModule.LightningStruck -= OnLightningStruck;

        if (_host is not null)
        {
            _host.Suppression.StateChanged -= OnSuppressionChanged;
            _host.Tray.UnregisterSection(TraySectionId);

            if (_host.Characters.Primary is CharacterAgent primaryAgent)
            {
                primaryAgent.ClearReactionBadge();
                primaryAgent.ClearAmbientReactionPose();
            }
        }
    }

    public void OnSettingsChanged(CompanionSettings settings)
    {
        if (_disposed || settings is null)
        {
            return;
        }

        _director.ApplySettings(settings.Ambient);
        if (!settings.Ambient.ShowSystemHudBadge && _host?.Characters.Primary is CharacterAgent primaryAgent)
        {
            primaryAgent.ClearReactionBadge();
        }

        if (_running)
        {
            _host?.Tray.RequestRebuild();
        }
    }

    private void OnMetricsSampled(SystemMetrics metrics)
    {
        if (!_running || _disposed || _host is null)
        {
            return;
        }

        MaybeRefreshTrayStats(metrics);
        EvaluateAndDispatch(metrics, lightningTriggered: false);
    }

    private void OnLightningStruck(MonitorInfo monitor, double originXPx)
    {
        if (!_running || _disposed || _host is null)
        {
            return;
        }

        SystemMetrics metrics = _systemMonitor.CurrentMetrics with { TimestampUtc = DateTimeOffset.UtcNow };
        EvaluateAndDispatch(metrics, lightningTriggered: true);
    }

    private void OnSuppressionChanged(SuppressionState state)
    {
        if (!_running || _disposed)
        {
            return;
        }

        bool dormant = state == SuppressionState.Dormant;
        _systemMonitor.SetPaused(dormant);

        if (IsReactionSuppressed(state) && _host?.Characters.Primary is CharacterAgent primaryAgent)
        {
            primaryAgent.ClearReactionBadge();
            primaryAgent.ClearAmbientReactionPose();
        }
    }

    private void EvaluateAndDispatch(SystemMetrics metrics, bool lightningTriggered)
    {
        if (_host is null)
        {
            return;
        }

        ICharacterController? primary = _host.Characters.Primary;
        string skinId = primary?.SkinId ?? _host.Settings.General.DefaultSkinId;
        PxPoint anchorPx = primary?.PositionPx ?? default;

        // Always evaluate so AlertEvaluator hysteresis & AC edge state stay current.
        AmbientReaction reaction = _director.Evaluate(
            _weatherModule.CurrentWeather,
            metrics,
            skinId,
            anchorPx,
            lightningTriggered);

        IReadOnlyList<SystemAlert> raisedAlerts = _director.LastAlerts;
        if (raisedAlerts.Count > 0 && SystemAlertRaised is not null)
        {
            for (int i = 0; i < raisedAlerts.Count; i++)
            {
                SystemAlertRaised.Invoke(raisedAlerts[i]);
            }
        }

        if (!reaction.HasReaction)
        {
            return;
        }

        if (IsReactionSuppressed(_host.Suppression.State))
        {
            return;
        }

        if (primary is not null)
        {
            MonitorInfo mon = _host.Overlay.GetMonitorAt(primary.PositionPx);
            if (_host.Suppression.IsMonitorHidden(mon.Handle))
            {
                return;
            }
        }

        ExecuteReaction(reaction);
    }

    private void ExecuteReaction(AmbientReaction reaction)
    {
        if (_host is null || !reaction.HasReaction)
        {
            return;
        }

        if (reaction.SuggestedVfx is not null)
        {
            _host.Vfx.Emit(reaction.SuggestedVfx);
        }

        if (!string.IsNullOrWhiteSpace(reaction.SfxKey))
        {
            _host.Audio.PlaySfx(reaction.SfxKey, 0.70);
        }

        if (_host.Characters.Primary is CharacterAgent primaryAgent)
        {
            if (_host.Settings.Ambient.ShowSystemHudBadge)
            {
                primaryAgent.ShowReactionBadge(reaction.Kind, reaction.DurationSec);
            }

            // Play a brief non-disruptive reaction pose via BehaviorPriority.WeatherReact lease;
            // CharacterAgent guards against UserDrag and immediately releases on drag start.
            if (!primaryAgent.IsBeingDragged)
            {
                primaryAgent.TryPlayAmbientReactionPose(reaction.SuggestedIntent, Math.Min(reaction.DurationSec, 3.0));
            }
        }
    }

    private void TriggerTestReaction(AmbientReactionKind kind)
    {
        if (_disposed || _host is null || IsReactionSuppressed(_host.Suppression.State))
        {
            return;
        }

        ICharacterController? primary = _host.Characters.Primary;
        string skinId = primary?.SkinId ?? _host.Settings.General.DefaultSkinId;
        PxPoint anchorPx = primary?.PositionPx ?? _host.Overlay.GetWorkAreaPx(default).Center;
        bool isAot = AmbientDirector.IsAotSkin(skinId);

        AmbientReaction reaction = kind switch
        {
            AmbientReactionKind.PowerChargeBurst => new AmbientReaction(
                Kind: AmbientReactionKind.PowerChargeBurst,
                Message: isAot ? "전원 연결! 입체기동 가스 완전 충전!" : "전원 연결! 초사이어인 파워 충전!",
                SuggestedIntent: CharacterIntent.Charge,
                SuggestedVfx: isAot
                    ? new VfxEvent(VfxKind.Lightning, "ambient.test.power", anchorPx, anchorPx, AccentArgb: 0xFFFFD54Fu, DurationSec: 1.0, Priority: VfxPriority.Normal, Intensity: 0.9, ReplaceGroup: "ambient.test")
                    : new VfxEvent(VfxKind.Aura, "ambient.test.power", anchorPx, anchorPx, AccentArgb: 0xFFFFEA00u, DurationSec: 1.2, Priority: VfxPriority.Normal, Intensity: 1.0, ReplaceGroup: "ambient.test"),
                SfxKey: isAot ? "sfx_aot_transform" : "sfx_dbz_charge",
                DurationSec: 3.0),

            AmbientReactionKind.CpuOverheat => new AmbientReaction(
                Kind: AmbientReactionKind.CpuOverheat,
                Message: isAot ? "CPU 과열! 거인의 증기가 뿜어져 나온다!" : "CPU 폭주! 전투력이 급상승 중!",
                SuggestedIntent: isAot ? CharacterIntent.Sweat : CharacterIntent.Charge,
                SuggestedVfx: isAot
                    ? new VfxEvent(VfxKind.SteamBurst, "ambient.test.cpu", anchorPx, anchorPx, AccentArgb: 0xFFCFD8DCu, DurationSec: 0.9, Priority: VfxPriority.Ambient, Intensity: 0.85, ReplaceGroup: "ambient.test")
                    : new VfxEvent(VfxKind.Aura, "ambient.test.cpu", anchorPx, anchorPx, AccentArgb: 0xFFFF9100u, DurationSec: 1.1, Priority: VfxPriority.Ambient, Intensity: 0.9, ReplaceGroup: "ambient.test"),
                SfxKey: isAot ? "sfx_aot_gas" : "sfx_dbz_aura",
                DurationSec: 3.5),

            AmbientReactionKind.LowBatteryTired => new AmbientReaction(
                Kind: AmbientReactionKind.LowBatteryTired,
                Message: isAot ? "배터리 부족! 가스를 아껴야 해." : "배터리가 얼마 안 남았어... 힘이 빠진다...",
                SuggestedIntent: CharacterIntent.Tired,
                SuggestedVfx: null,
                SfxKey: isAot ? "sfx_aot_collapse" : null,
                DurationSec: 4.0),

            _ => AmbientReaction.None
        };

        ExecuteReaction(reaction);
    }

    private void ToggleEnabled()
    {
        if (_host is null)
        {
            return;
        }

        bool next = !_host.Settings.Ambient.Enabled;
        _host.Settings.Ambient.Enabled = next;
        _director.Enabled = next;
        if (!next && _host.Characters.Primary is CharacterAgent primaryAgent)
        {
            primaryAgent.ClearReactionBadge();
            primaryAgent.ClearAmbientReactionPose();
        }

        _host.SaveSettings();
        _host.Tray.RequestRebuild();
    }

    private void ToggleHudBadge()
    {
        if (_host is null)
        {
            return;
        }

        bool next = !_host.Settings.Ambient.ShowSystemHudBadge;
        _host.Settings.Ambient.ShowSystemHudBadge = next;
        if (!next && _host.Characters.Primary is CharacterAgent primaryAgent)
        {
            primaryAgent.ClearReactionBadge();
        }

        _host.SaveSettings();
        _host.Tray.RequestRebuild();
    }

    private void MaybeRefreshTrayStats(SystemMetrics metrics)
    {
        if (_host is null)
        {
            return;
        }

        int cpu = (int)Math.Round(metrics.CpuPercent);
        int ram = (int)Math.Round(metrics.MemoryLoadPercent);
        int bat = metrics.Battery.Percent;
        bool onAc = metrics.Battery.OnAc;

        DateTimeOffset now = metrics.TimestampUtc;
        bool firstUpdate = _lastTrayCpu < 0;
        bool significantDelta =
            Math.Abs(cpu - _lastTrayCpu) >= 10 ||
            Math.Abs(ram - _lastTrayRam) >= 5 ||
            bat != _lastTrayBattery ||
            onAc != _lastTrayOnAc;

        if (firstUpdate || (significantDelta && (now - _lastTrayStatsRebuildUtc).TotalSeconds >= TrayStatsRefreshMinSec))
        {
            _lastTrayCpu = cpu;
            _lastTrayRam = ram;
            _lastTrayBattery = bat;
            _lastTrayOnAc = onAc;
            _lastTrayStatsRebuildUtc = now;
            _host.Tray.RequestRebuild();
        }
    }

    private IReadOnlyList<TrayItemSpec> BuildTrayItems()
    {
        if (_host is null)
        {
            return Array.Empty<TrayItemSpec>();
        }

        AmbientSettings settings = _host.Settings.Ambient;
        string statsLine = SystemMonitor.FormatTraySummary(_systemMonitor.CurrentMetrics);

        var children = new List<TrayItemSpec>
        {
            new(
                Id: "ambient.stats",
                Label: statsLine,
                Kind: TrayItemKind.Action,
                IsEnabled: false),
            TrayItemSpec.Separator("ambient.sep1"),
            new(
                Id: "ambient.enabled",
                Label: "시스템 & 날씨 반응 활성화",
                Kind: TrayItemKind.Toggle,
                IsChecked: settings.Enabled,
                OnClick: ToggleEnabled),
            new(
                Id: "ambient.badge",
                Label: "반응 배지 표시",
                Kind: TrayItemKind.Toggle,
                IsChecked: settings.ShowSystemHudBadge,
                OnClick: ToggleHudBadge),
            TrayItemSpec.Separator("ambient.sep2"),
            new(
                Id: "ambient.test.power",
                Label: "파워업 반응 테스트",
                Kind: TrayItemKind.Action,
                OnClick: () => TriggerTestReaction(AmbientReactionKind.PowerChargeBurst)),
            new(
                Id: "ambient.test.overheat",
                Label: "과열 반응 테스트",
                Kind: TrayItemKind.Action,
                OnClick: () => TriggerTestReaction(AmbientReactionKind.CpuOverheat)),
            new(
                Id: "ambient.test.lowbat",
                Label: "저배터리 반응 테스트",
                Kind: TrayItemKind.Action,
                OnClick: () => TriggerTestReaction(AmbientReactionKind.LowBatteryTired))
        };

        return new[]
        {
            new TrayItemSpec(
                Id: "ambient.submenu",
                Label: "시스템 상태 & 반응 (Ambient)",
                Kind: TrayItemKind.Submenu,
                Children: children)
        };
    }

    private static bool IsReactionSuppressed(SuppressionState state) =>
        state is SuppressionState.Dormant
            or SuppressionState.PresentationGhost
            or SuppressionState.PresentationPresenter;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Stop();
        _disposed = true;
        _systemMonitor.Dispose();
    }
}
