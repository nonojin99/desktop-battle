using System.Globalization;
using System.Windows.Media.Imaging;
using DesktopCompanion.Core.Config;
using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Core.Physics;
using DesktopCompanion.Core.Weather;
using DesktopCompanion.Overlay;
using DesktopCompanion.Shell;

namespace DesktopCompanion.Modules.Weather;

/// <summary>
/// Stage 2 Desktop Weather module: fetches keyless live weather from Open-Meteo (with cache &amp; backoff),
/// drives per-monitor half-resolution WriteableBitmap weather rendering and window-ledge snow caps,
/// registers Ctrl+Alt+W mode cycling and the "날씨 효과 (Weather)" tray submenu, and respects all suppression states.
/// </summary>
internal sealed class WeatherModule : ICompanionModule
{
    private const string HotkeyIdWeatherCycle = "weatherSimCycle";
    private const string TraySectionId = "stage2Weather";
    private const double WeatherRenderIntervalSec = 1.0 / 30.0;

    private readonly record struct CityPreset(string Name, double Latitude, double Longitude);

    private static readonly CityPreset[] CityPresets =
    {
        new("서울", 37.5665, 126.9780),
        new("부산", 35.1796, 129.0756),
        new("인천", 37.4563, 126.7052),
        new("대구", 35.8714, 128.6014),
        new("제주", 33.4996, 126.5312),
        new("도쿄", 35.6762, 139.6503),
        new("뉴욕", 40.7128, -74.0060),
        new("런던", 51.5074, -0.1278)
    };

    private readonly OverlayHost _overlayHost;
    private readonly OpenMeteoClient _client;
    private readonly WeatherBitmapRenderer _renderer = new();
    private readonly SnowCapField _snowCaps = new();
    private readonly Dictionary<nint, WeatherParticleSimulation> _simulations = new();
    private readonly List<nint> _staleMonitorHandles = new(4);

    private ICompanionHost? _host;
    private WeatherSimulator _simulator = new(WeatherSimMode.Live);
    private PlatformMap _platformMap = PlatformMap.Build(DesktopSnapshot.Empty);
    private WeatherState? _liveWeather;
    private WeatherState _currentWeather = WeatherState.ClearDefault;
    private System.Threading.Timer? _refreshTimer;
    private CancellationTokenSource? _networkCts;
    private CancellationTokenSource? _requestCts;
    private CitySearchWindow? _activeSearchWindow;

    private double _renderAccumulatorSec;
    private long _fetchGeneration;
    private bool _running;
    private bool _hasActiveVisuals;
    private bool _disposed;

    public string ModuleId => "stage2Weather";

    public string DisplayName => "Stage 2: Desktop Weather";

    public ModuleNeeds Needs => ModuleNeeds.FrameLoop | ModuleNeeds.WindowTracking | ModuleNeeds.Network;

    public WeatherState CurrentWeather => _currentWeather;

    public WeatherSimMode SimMode => _simulator.Mode;

    /// <summary>
    /// True while weather particles, melting/accumulated snow caps, or lightning tint are actively rendering.
    /// When false (e.g. Clear/Off with 0 snow caps), FxLayerWindow hides and FrameLoop can drop to Low tier.
    /// </summary>
    public bool HasActiveVisuals => _running && _hasActiveVisuals;

    public event Action<WeatherState>? WeatherChanged;

    public event Action<MonitorInfo, double>? LightningStruck;

    public WeatherModule(OverlayHost overlayHost, OpenMeteoClient? client = null)
    {
        _overlayHost = overlayHost ?? throw new ArgumentNullException(nameof(overlayHost));
        _client = client ?? new OpenMeteoClient();
    }

    public void Initialize(ICompanionHost host)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));

        WeatherSettings ws = _host.Settings.Weather;
        _simulator = new WeatherSimulator(ws.SimMode);
        if (!ws.Enabled && _simulator.Mode != WeatherSimMode.Off)
        {
            _simulator.SetMode(WeatherSimMode.Off);
        }

        // Load cached live weather offline-safely before first network attempt.
        _liveWeather = _client.TryLoadCachedWeather(ws.CityName, ws.Latitude, ws.Longitude)
                       ?? CreateFallbackClearState(ws);

        UpdateResolvedWeather(notify: false);
        RebuildPlatformMap(_host.Windows.Current);
        ReconcileMonitorSimulations();
    }

    public void Start()
    {
        if (_disposed || _running || _host is null)
        {
            return;
        }

        _running = true;
        _networkCts = new CancellationTokenSource();

        _host.Windows.SnapshotUpdated += OnSnapshotUpdated;
        _host.Suppression.StateChanged += OnSuppressionChanged;
        _overlayHost.DisplayManager.MonitorsChanged += OnMonitorsChanged;

        _host.Hotkeys.Register(HotkeyIdWeatherCycle, _host.Settings.Hotkeys.WeatherSimCycle, CycleSimMode);
        _host.Tray.RegisterSection(TraySectionId, 30, BuildTrayItems);

        RebuildPlatformMap(_host.Windows.Current);
        ReconcileMonitorSimulations();
        UpdateResolvedWeather(notify: true);

        // Kick off initial async live weather fetch (never blocks UI thread) and schedule periodic refresh.
        ScheduleRefreshTimer();
        TriggerLiveRefresh(bypassBackoff: false);
    }

    public void Stop()
    {
        if (!_running)
        {
            return;
        }

        _running = false;
        _hasActiveVisuals = false;

        StopRefreshTimer();
        CancelNetworkOperations();
        CloseSearchWindow();

        if (_host is not null)
        {
            _host.Windows.SnapshotUpdated -= OnSnapshotUpdated;
            _host.Suppression.StateChanged -= OnSuppressionChanged;
            _host.Hotkeys.Unregister(HotkeyIdWeatherCycle);
            _host.Tray.UnregisterSection(TraySectionId);
        }

        _overlayHost.DisplayManager.MonitorsChanged -= OnMonitorsChanged;

        ClearAllSimulations();
        _snowCaps.Clear();
        _overlayHost.ClearAllWeather(releaseBitmaps: true);
    }

    public void OnSettingsChanged(CompanionSettings settings)
    {
        if (_disposed || settings is null)
        {
            return;
        }

        WeatherSettings ws = settings.Weather;
        WeatherSimMode parsed = WeatherSimulator.ParseMode(ws.SimMode, WeatherSimMode.Live);
        if (!ws.Enabled)
        {
            parsed = WeatherSimMode.Off;
        }

        _simulator.SetMode(parsed);
        if (_simulator.IsOff)
        {
            ClearVisualsImmediately();
        }

        UpdateResolvedWeather(notify: true);
        if (_running)
        {
            ScheduleRefreshTimer();
            _host?.Tray.RequestRebuild();
        }
    }

    /// <summary>
    /// Advances per-monitor weather simulations, snow-cap accumulation/shedding, and half-res bitmap rendering.
    /// Invoked from CompanionHost's FrameLoop tick.
    /// </summary>
    public void Step(double dtSec, double totalTimeSec)
    {
        if (!_running || _disposed || _host is null)
        {
            return;
        }

        SuppressionState suppression = _host.Suppression.State;
        if (IsWeatherSuppressed(suppression))
        {
            if (_hasActiveVisuals)
            {
                _hasActiveVisuals = false;
                _overlayHost.ClearAllWeather(releaseBitmaps: false);
            }

            return;
        }

        WeatherSettings ws = _host.Settings.Weather;
        if (_simulator.IsOff || !ws.Enabled)
        {
            if (_hasActiveVisuals)
            {
                ClearVisualsImmediately();
            }

            return;
        }

        WeatherState weather = _currentWeather;
        bool precipitating = WmoWeatherMapper.IsPrecipitating(weather);
        bool thunderstorm = WmoWeatherMapper.IsThunderstorm(weather.Kind);

        // Fast idle exit: when weather is Clear/Calm with 0 snow caps and 0 leftover particles,
        // keep FxLayerWindow hidden so idle CPU/GPU stays near 0%.
        if (!precipitating && !thunderstorm && !AnySimulationHasParticlesOrFlash() && _snowCaps.ActiveCapCount == 0)
        {
            if (_hasActiveVisuals)
            {
                _hasActiveVisuals = false;
                _overlayHost.ClearAllWeather(releaseBitmaps: false);
            }

            return;
        }

        // Throttle weather particle stepping & WriteableBitmap rasterization to ~30fps.
        _renderAccumulatorSec += Math.Clamp(dtSec, 0.0, 0.05);
        if (_renderAccumulatorSec < WeatherRenderIntervalSec)
        {
            return;
        }

        double stepDt = Math.Min(_renderAccumulatorSec, WeatherParticleSimulation.MaxDtSec);
        _renderAccumulatorSec = 0.0;

        ReconcileMonitorSimulations();

        bool snowAccumEnabled = ws.SnowAccumulationEnabled;
        if (!snowAccumEnabled && _snowCaps.ActiveCapCount > 0)
        {
            _snowCaps.Clear();
        }

        IReadOnlyList<ShedSnowClump> shedClumps = _snowCaps.Update(stepDt, _platformMap, weather, totalTimeSec);
        IReadOnlyList<SnowCapSpan>? capSpans = _snowCaps.ActiveCapCount > 0
            ? _snowCaps.GetRenderSpans()
            : null;

        double densityScale = ws.ParticleDensity;
        double resScale = ws.ParticleResolutionScale;
        bool lightningEnabled = ws.Lightning;
        bool reduceFlashing = _host.Settings.General.ReduceFlashing;

        bool anyMonitorVisible = false;
        IReadOnlyList<MonitorInfo> monitors = _overlayHost.Monitors;

        for (int i = 0; i < monitors.Count; i++)
        {
            MonitorInfo mon = monitors[i];
            FxLayerWindow? layer = _overlayHost.GetFxLayerForMonitor(mon.Handle);
            if (layer is null)
            {
                continue;
            }

            if (_host.Suppression.IsMonitorHidden(mon.Handle))
            {
                layer.SetWeatherActive(false);
                continue;
            }

            if (!_simulations.TryGetValue(mon.Handle, out WeatherParticleSimulation? sim))
            {
                sim = new WeatherParticleSimulation(mon, seed: ComputeMonitorSeed(mon.Handle));
                _simulations[mon.Handle] = sim;
            }

            if (shedClumps.Count > 0)
            {
                sim.AddShedClumps(shedClumps);
            }

            sim.Step(
                stepDt,
                weather,
                _platformMap,
                snowAccumEnabled ? _snowCaps : null,
                densityScale,
                snowAccumEnabled,
                lightningEnabled,
                reduceFlashing);

            if (sim.LightningTriggeredThisStep)
            {
                EmitLightningStrike(mon, sim.LightningOriginXPx);
            }

            if (WeatherBitmapRenderer.HasVisibleContent(sim, capSpans, mon))
            {
                WriteableBitmap? bitmap = layer.EnsureWeatherBitmap(resScale);
                if (bitmap is not null && _renderer.Render(bitmap, mon, sim, capSpans))
                {
                    layer.SetWeatherActive(true);
                    anyMonitorVisible = true;
                }
                else
                {
                    layer.SetWeatherActive(false);
                }
            }
            else
            {
                layer.SetWeatherActive(false);
            }
        }

        _hasActiveVisuals = anyMonitorVisible;
    }

    public void CycleSimMode()
    {
        if (_disposed || _host is null)
        {
            return;
        }

        WeatherSimMode next = _simulator.CycleNext();
        ApplySimMode(next, persist: true);
    }

    public void SetSimMode(WeatherSimMode mode)
    {
        if (_disposed || _host is null)
        {
            return;
        }

        ApplySimMode(mode, persist: true);
    }

    private void ApplySimMode(WeatherSimMode mode, bool persist)
    {
        if (_host is null)
        {
            return;
        }

        _simulator.SetMode(mode);
        _host.Settings.Weather.SimMode = mode.ToString();
        _host.Settings.Weather.Enabled = mode != WeatherSimMode.Off;
        _host.Settings.Weather.Simulate = mode == WeatherSimMode.Live ? "off" : mode.ToString().ToLowerInvariant();

        if (mode == WeatherSimMode.Off)
        {
            ClearVisualsImmediately();
        }
        else if (mode == WeatherSimMode.Clear)
        {
            // Clear airborne drops immediately on manual switch to Clear; any snow caps melt naturally or clear cleanly.
            ClearAllSimulations();
        }

        UpdateResolvedWeather(notify: true);

        if (persist)
        {
            _host.SaveSettings();
        }

        _host.Tray.RequestRebuild();

        if (mode == WeatherSimMode.Live)
        {
            TriggerLiveRefresh(bypassBackoff: false);
        }
    }

    private void SetSnowAccumulationEnabled(bool enabled)
    {
        if (_host is null)
        {
            return;
        }

        _host.Settings.Weather.SnowAccumulationEnabled = enabled;
        _host.Settings.Weather.SnowAccumulation = enabled;
        if (!enabled)
        {
            _snowCaps.Clear();
        }

        _host.SaveSettings();
        _host.Tray.RequestRebuild();
    }

    private void SetParticleDensity(double density)
    {
        if (_host is null)
        {
            return;
        }

        double clamped = Math.Clamp(density, 0.25, 1.5);
        _host.Settings.Weather.ParticleDensity = clamped;
        _host.Settings.Weather.RainDensity = clamped;
        _host.SaveSettings();
        _host.Tray.RequestRebuild();
    }

    private void SelectCity(string name, double latitude, double longitude)
    {
        if (_host is null || string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        _host.Settings.Weather.CityName = name.Trim();
        _host.Settings.Weather.Latitude = Math.Clamp(latitude, -90.0, 90.0);
        _host.Settings.Weather.Longitude = Math.Clamp(longitude, -180.0, 180.0);

        if (_liveWeather is not null)
        {
            _liveWeather = _liveWeather with
            {
                LocationLabel = _host.Settings.Weather.CityName,
                Latitude = _host.Settings.Weather.Latitude,
                Longitude = _host.Settings.Weather.Longitude
            };
        }

        UpdateResolvedWeather(notify: true);
        _host.SaveSettings();
        _host.Tray.RequestRebuild();

        _client.ResetBackoff();
        TriggerLiveRefresh(bypassBackoff: true);
    }

    private void OpenCitySearchDialog()
    {
        if (_disposed || _host is null)
        {
            return;
        }

        if (_activeSearchWindow is not null)
        {
            _activeSearchWindow.Activate();
            return;
        }

        var dialog = new CitySearchWindow(_client, _host.Settings.Weather.CityName);
        _activeSearchWindow = dialog;
        try
        {
            bool? result = dialog.ShowDialog();
            if (result == true && dialog.SelectedCandidate is { } chosen)
            {
                SelectCity(chosen.Name, chosen.Latitude, chosen.Longitude);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"CitySearchWindow failed: {ex.Message}");
        }
        finally
        {
            _activeSearchWindow = null;
        }
    }

    private IReadOnlyList<TrayItemSpec> BuildTrayItems()
    {
        if (_host is null)
        {
            return Array.Empty<TrayItemSpec>();
        }

        WeatherSettings ws = _host.Settings.Weather;
        WeatherSimMode mode = _simulator.Mode;

        string headerText = FormatWeatherHeaderText(_currentWeather, mode);

        var densityChildren = new[]
        {
            new TrayItemSpec(
                Id: "weather.density.low",
                Label: "낮음 (0.5x)",
                Kind: TrayItemKind.Toggle,
                IsChecked: Math.Abs(ws.ParticleDensity - 0.5) < 0.05,
                OnClick: () => SetParticleDensity(0.5)),
            new TrayItemSpec(
                Id: "weather.density.normal",
                Label: "보통 (1.0x)",
                Kind: TrayItemKind.Toggle,
                IsChecked: Math.Abs(ws.ParticleDensity - 1.0) < 0.05,
                OnClick: () => SetParticleDensity(1.0)),
            new TrayItemSpec(
                Id: "weather.density.high",
                Label: "높음 (1.5x)",
                Kind: TrayItemKind.Toggle,
                IsChecked: Math.Abs(ws.ParticleDensity - 1.5) < 0.05,
                OnClick: () => SetParticleDensity(1.5))
        };

        var cityChildren = new List<TrayItemSpec>(CityPresets.Length + 2);
        for (int i = 0; i < CityPresets.Length; i++)
        {
            CityPreset preset = CityPresets[i];
            bool selected = string.Equals(ws.CityName, preset.Name, StringComparison.OrdinalIgnoreCase) ||
                            (Math.Abs(ws.Latitude - preset.Latitude) < 0.05 && Math.Abs(ws.Longitude - preset.Longitude) < 0.05);
            cityChildren.Add(new TrayItemSpec(
                Id: $"weather.city.{i}",
                Label: preset.Name,
                Kind: TrayItemKind.Toggle,
                IsChecked: selected,
                OnClick: () => SelectCity(preset.Name, preset.Latitude, preset.Longitude)));
        }

        cityChildren.Add(TrayItemSpec.Separator("weather.city.sep"));
        cityChildren.Add(new TrayItemSpec(
            Id: "weather.city.search",
            Label: "도시 직접 검색...",
            Kind: TrayItemKind.Action,
            OnClick: OpenCitySearchDialog));

        var submenuChildren = new List<TrayItemSpec>
        {
            new(
                Id: "weather.header",
                Label: headerText,
                Kind: TrayItemKind.Action,
                ShortcutHint: _host.Settings.Hotkeys.WeatherSimCycle,
                IsEnabled: false),
            TrayItemSpec.Separator("weather.sep1"),
            CreateModeItem(WeatherSimMode.Live, "실시간 (Live)", mode),
            CreateModeItem(WeatherSimMode.Clear, "맑음 (Clear)", mode),
            CreateModeItem(WeatherSimMode.Rain, "비 (Rain)", mode),
            CreateModeItem(WeatherSimMode.HeavyRain, "폭우 (HeavyRain)", mode),
            CreateModeItem(WeatherSimMode.Snow, "눈 (Snow)", mode),
            CreateModeItem(WeatherSimMode.Thunderstorm, "뇌우 (Thunderstorm)", mode),
            CreateModeItem(WeatherSimMode.Off, "끄기 (Off)", mode),
            TrayItemSpec.Separator("weather.sep2"),
            new(
                Id: "weather.snowAccum",
                Label: "창 위 눈 쌓임",
                Kind: TrayItemKind.Toggle,
                IsChecked: ws.SnowAccumulationEnabled,
                OnClick: () => SetSnowAccumulationEnabled(!ws.SnowAccumulationEnabled)),
            new(
                Id: "weather.density",
                Label: "입자 밀도",
                Kind: TrayItemKind.Submenu,
                Children: densityChildren),
            new(
                Id: "weather.city",
                Label: $"도시 선택 ({ws.CityName})",
                Kind: TrayItemKind.Submenu,
                Children: cityChildren),
            TrayItemSpec.Separator("weather.sep3"),
            new(
                Id: "weather.refresh",
                Label: "지금 날씨 새로고침",
                Kind: TrayItemKind.Action,
                OnClick: () =>
                {
                    _client.ResetBackoff();
                    TriggerLiveRefresh(bypassBackoff: true);
                })
        };

        return new[]
        {
            new TrayItemSpec(
                Id: "weather.submenu",
                Label: "날씨 효과 (Weather)",
                Kind: TrayItemKind.Submenu,
                Children: submenuChildren)
        };
    }

    private TrayItemSpec CreateModeItem(WeatherSimMode targetMode, string label, WeatherSimMode currentMode) =>
        new(
            Id: $"weather.mode.{targetMode}",
            Label: label,
            Kind: TrayItemKind.Toggle,
            IsChecked: currentMode == targetMode,
            OnClick: () => SetSimMode(targetMode));

    private static string FormatWeatherHeaderText(WeatherState state, WeatherSimMode mode)
    {
        if (mode == WeatherSimMode.Off)
        {
            return $"{state.LocationLabel} · 꺼짐 [Off]";
        }

        string kindLabel = WmoWeatherMapper.GetKoreanLabel(state.Kind, state.Intensity);
        int roundedTemp = (int)Math.Round(state.TemperatureC);
        string tempText = roundedTemp.ToString(CultureInfo.InvariantCulture);

        string tag = mode != WeatherSimMode.Live
            ? "시뮬레이션"
            : state.Source switch
            {
                WeatherSource.Live => "실시간",
                WeatherSource.Cached => state.IsStale ? "캐시·오래됨" : "캐시",
                _ => "기본"
            };

        return $"{state.LocationLabel} · {kindLabel} {tempText}°C [{tag}]";
    }

    private void EmitLightningStrike(MonitorInfo monitor, double originXPx)
    {
        if (_host is null)
        {
            return;
        }

        double scale = monitor.Scale > 0.0 ? monitor.Scale : 1.0;
        double strikeY = monitor.BoundsPx.Top + Math.Min(monitor.BoundsPx.Height * 0.35, 220.0 * scale);
        var origin = new PxPoint(originXPx, strikeY);
        var topTarget = new PxPoint(originXPx, monitor.BoundsPx.Top);

        var ev = new VfxEvent(
            Kind: VfxKind.Lightning,
            Source: "stage2Weather",
            OriginPx: origin,
            TargetPx: topTarget,
            AccentArgb: 0xFFE1F5FEu,
            DurationSec: 0.40,
            Priority: VfxPriority.Ambient,
            Intensity: 0.85,
            ReplaceGroup: "weather.lightning");

        _host.Vfx.Emit(ev);
        _host.Audio.PlaySfx("sfx_dbz_lightning", 0.45);
        LightningStruck?.Invoke(monitor, originXPx);
    }

    private void TriggerLiveRefresh(bool bypassBackoff)
    {
        ICompanionHost? host = _host;
        if (_disposed || !_running || host is null)
        {
            return;
        }

        // Guarantee all Settings, Suppression, and CTS state is touched strictly on the UI thread.
        if (!host.Ui.CheckAccess())
        {
            host.Ui.Post(() => TriggerLiveRefresh(bypassBackoff));
            return;
        }

        if (host.Suppression.State == SuppressionState.Dormant && !bypassBackoff)
        {
            return;
        }

        if (_requestCts is not null)
        {
            if (!bypassBackoff)
            {
                return;
            }

            // Explicit refresh or city change supersedes any in-flight request immediately.
            CancelAndDisposeRequestCts();
        }

        CancellationTokenSource? rootCts = _networkCts;
        if (rootCts is null)
        {
            return;
        }

        CancellationTokenSource requestCts;
        CancellationToken ct;
        try
        {
            if (rootCts.IsCancellationRequested)
            {
                return;
            }

            requestCts = CancellationTokenSource.CreateLinkedTokenSource(rootCts.Token);
            ct = requestCts.Token;
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        _requestCts = requestCts;
        long generation = ++_fetchGeneration;

        WeatherSettings ws = host.Settings.Weather;
        double lat = ws.Latitude;
        double lon = ws.Longitude;
        string city = ws.CityName;

        _ = Task.Run(async () =>
        {
            WeatherState? fetched = null;
            try
            {
                fetched = await _client
                    .FetchCurrentWeatherAsync(lat, lon, city, ct, bypassBackoff)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Superseded or stopped.
            }
            catch (Exception ex)
            {
                Log.Warn($"WeatherModule background refresh error: {ex.Message}");
            }
            finally
            {
                host.Ui.Post(() =>
                {
                    if (ReferenceEquals(_requestCts, requestCts))
                    {
                        _requestCts = null;
                    }

                    requestCts.Dispose();

                    if (_disposed || !_running || generation != _fetchGeneration || fetched is null)
                    {
                        return;
                    }

                    _liveWeather = fetched;
                    UpdateResolvedWeather(notify: true);
                    host.Tray.RequestRebuild();
                });
            }
        }, CancellationToken.None);
    }

    private void ScheduleRefreshTimer()
    {
        StopRefreshTimer();
        if (_disposed || !_running || _host is null)
        {
            return;
        }

        int minutes = Math.Clamp(_host.Settings.Weather.RefreshMinutes, 5, 120);
        TimeSpan interval = TimeSpan.FromMinutes(minutes);
        _refreshTimer = new System.Threading.Timer(
            _ =>
            {
                ICompanionHost? host = _host;
                if (!_disposed && _running && host is not null)
                {
                    host.Ui.Post(() => TriggerLiveRefresh(bypassBackoff: false));
                }
            },
            null,
            interval,
            interval);
    }

    private void StopRefreshTimer()
    {
        _refreshTimer?.Dispose();
        _refreshTimer = null;
    }

    private void UpdateResolvedWeather(bool notify)
    {
        WeatherState next = _simulator.Resolve(_liveWeather, DateTimeOffset.UtcNow);
        bool changed = !Equals(_currentWeather, next);
        _currentWeather = next;

        if (notify && changed)
        {
            WeatherChanged?.Invoke(_currentWeather);
        }
    }

    private void OnSnapshotUpdated(DesktopSnapshot snapshot)
    {
        RebuildPlatformMap(snapshot);
    }

    private void RebuildPlatformMap(DesktopSnapshot snapshot)
    {
        // Weather rain splashes and snow caps span the entire visible top border of open windows.
        _platformMap = PlatformMap.Build(
            snapshot,
            minSegmentLengthPx: 16.0,
            headroomPx: 0.0,
            avoidCaptionButtons: false);
    }

    private void OnMonitorsChanged(IReadOnlyList<MonitorInfo> _)
    {
        if (!_disposed && _running)
        {
            ReconcileMonitorSimulations();
        }
    }

    private void OnSuppressionChanged(SuppressionState state)
    {
        if (_disposed || !_running)
        {
            return;
        }

        if (IsWeatherSuppressed(state))
        {
            _hasActiveVisuals = false;
            _overlayHost.ClearAllWeather(releaseBitmaps: false);
        }
        else if (state == SuppressionState.Active)
        {
            // Refresh stale weather if returning from long Dormant session.
            if (_liveWeather is null || (DateTimeOffset.UtcNow - _liveWeather.FetchedAt) > TimeSpan.FromMinutes(15))
            {
                TriggerLiveRefresh(bypassBackoff: false);
            }
        }
    }

    private void ReconcileMonitorSimulations()
    {
        IReadOnlyList<MonitorInfo> monitors = _overlayHost.Monitors;
        for (int i = 0; i < monitors.Count; i++)
        {
            MonitorInfo mon = monitors[i];
            if (_simulations.TryGetValue(mon.Handle, out WeatherParticleSimulation? sim))
            {
                sim.UpdateMonitor(mon);
            }
            else
            {
                _simulations[mon.Handle] = new WeatherParticleSimulation(mon, seed: ComputeMonitorSeed(mon.Handle));
            }
        }

        _staleMonitorHandles.Clear();
        foreach (nint handle in _simulations.Keys)
        {
            bool stillPresent = false;
            for (int i = 0; i < monitors.Count; i++)
            {
                if (monitors[i].Handle == handle)
                {
                    stillPresent = true;
                    break;
                }
            }

            if (!stillPresent)
            {
                _staleMonitorHandles.Add(handle);
            }
        }

        for (int i = 0; i < _staleMonitorHandles.Count; i++)
        {
            _simulations.Remove(_staleMonitorHandles[i]);
        }
    }

    private bool AnySimulationHasParticlesOrFlash()
    {
        foreach (WeatherParticleSimulation sim in _simulations.Values)
        {
            if (sim.ActiveRainCount > 0 ||
                sim.ActiveSnowCount > 0 ||
                sim.ActiveSplashCount > 0 ||
                sim.ActiveSnowClumpCount > 0 ||
                sim.LightningFlashAlpha > 0.004)
            {
                return true;
            }
        }

        return false;
    }

    private void ClearVisualsImmediately()
    {
        ClearAllSimulations();
        _snowCaps.Clear();
        _hasActiveVisuals = false;
        _overlayHost.ClearAllWeather(releaseBitmaps: false);
    }

    private void ClearAllSimulations()
    {
        foreach (WeatherParticleSimulation sim in _simulations.Values)
        {
            sim.Clear();
        }
    }

    private void CancelAndDisposeRequestCts()
    {
        if (_requestCts is not null)
        {
            CancellationTokenSource old = _requestCts;
            _requestCts = null;
            try
            {
                old.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    private void CancelNetworkOperations()
    {
        _fetchGeneration++;
        CancelAndDisposeRequestCts();

        if (_networkCts is not null)
        {
            CancellationTokenSource root = _networkCts;
            _networkCts = null;
            try
            {
                root.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            root.Dispose();
        }
    }

    private void CloseSearchWindow()
    {
        if (_activeSearchWindow is not null)
        {
            try
            {
                _activeSearchWindow.Close();
            }
            catch
            {
                // Ignore if already closed.
            }

            _activeSearchWindow = null;
        }
    }

    private static bool IsWeatherSuppressed(SuppressionState state) =>
        state is SuppressionState.Dormant
            or SuppressionState.PresentationGhost
            or SuppressionState.PresentationPresenter;

    private static int ComputeMonitorSeed(nint handle)
    {
        unchecked
        {
            long v = handle.ToInt64();
            int hash = (int)(v ^ (v >> 32)) ^ 0x5A17B321;
            return hash == 0 ? 1337 : hash;
        }
    }

    private static WeatherState CreateFallbackClearState(WeatherSettings ws) =>
        WeatherState.ClearDefault with
        {
            LocationLabel = string.IsNullOrWhiteSpace(ws.CityName) ? "Seoul" : ws.CityName.Trim(),
            Latitude = ws.Latitude,
            Longitude = ws.Longitude,
            Source = WeatherSource.Cached
        };

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Stop();
        _disposed = true;
        _simulations.Clear();
    }
}
