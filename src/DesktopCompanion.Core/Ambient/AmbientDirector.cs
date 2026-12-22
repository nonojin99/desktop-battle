using DesktopCompanion.Core.Config;
using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Core.Weather;

namespace DesktopCompanion.Core.Ambient;

/// <summary>
/// Combines live <see cref="WeatherState"/>, 1Hz <see cref="SystemMetrics"/>, and
/// <see cref="SystemAlertEvaluator"/> edges into skin-aware <see cref="AmbientReaction"/>
/// recommendations with global cooldown throttling.
/// </summary>
public sealed class AmbientDirector
{
    public const double DefaultGlobalCooldownSec = 20.0;
    public const double DefaultWeatherRepeatIntervalSec = 120.0;

    private DateTimeOffset? _lastReactionUtc;
    private DateTimeOffset? _lastWeatherReactionUtc;
    private WeatherKind _lastReactedWeatherKind = WeatherKind.Unknown;

    public SystemAlertEvaluator AlertEvaluator { get; }

    public IReadOnlyList<SystemAlert> LastAlerts { get; private set; } = Array.Empty<SystemAlert>();

    public bool Enabled { get; set; } = true;

    public double GlobalCooldownSec { get; set; }

    public double WeatherRepeatIntervalSec { get; set; }

    public AmbientDirector(
        SystemAlertEvaluator? alertEvaluator = null,
        double globalCooldownSec = DefaultGlobalCooldownSec,
        double weatherRepeatIntervalSec = DefaultWeatherRepeatIntervalSec)
    {
        AlertEvaluator = alertEvaluator ?? new SystemAlertEvaluator();
        GlobalCooldownSec = Math.Max(0.0, globalCooldownSec);
        WeatherRepeatIntervalSec = Math.Max(0.0, weatherRepeatIntervalSec);
    }

    public AmbientDirector(AmbientSettings settings)
        : this(
            new SystemAlertEvaluator(settings ?? throw new ArgumentNullException(nameof(settings))),
            settings.ReactionCooldownSeconds,
            DefaultWeatherRepeatIntervalSec)
    {
        Enabled = settings.Enabled;
    }

    public void ApplySettings(AmbientSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Enabled = settings.Enabled;
        GlobalCooldownSec = Math.Clamp(settings.ReactionCooldownSeconds, 0.0, 300.0);
        AlertEvaluator.ApplySettings(settings);
    }

    /// <summary>
    /// Evaluates current weather and system telemetry, returning an <see cref="AmbientReaction"/>
    /// (or <see cref="AmbientReaction.None"/> when disabled, throttled by global cooldown, or calm).
    /// </summary>
    public AmbientReaction Evaluate(
        WeatherState weather,
        SystemMetrics metrics,
        string? skinId = CompanionSettings.DefaultCharacterSkinId,
        PxPoint characterAnchorPx = default,
        bool lightningTriggered = false)
    {
        ArgumentNullException.ThrowIfNull(weather);
        ArgumentNullException.ThrowIfNull(metrics);

        // Always advance the underlying alert state machine so AC baseline and hysteresis stay accurate.
        IReadOnlyList<SystemAlert> alerts = AlertEvaluator.Evaluate(metrics);
        LastAlerts = alerts;

        if (!Enabled)
        {
            return AmbientReaction.None;
        }

        DateTimeOffset now = metrics.TimestampUtc;
        if (IsOnGlobalCooldown(now))
        {
            return AmbientReaction.None;
        }

        bool isAot = IsAotSkin(skinId);
        bool isWc = IsWarcraftSkin(skinId);

        // 1. System alert reactions (highest priority).
        AmbientReaction? systemReaction = TryCreateSystemReaction(alerts, isAot, isWc, characterAnchorPx);
        if (systemReaction is not null)
        {
            _lastReactionUtc = now;
            return systemReaction;
        }

        // 2. Weather reactions (storm startle, snow play, rain shelter).
        AmbientReaction? weatherReaction = TryCreateWeatherReaction(weather, now, isAot, isWc, characterAnchorPx, lightningTriggered);
        if (weatherReaction is not null)
        {
            _lastReactionUtc = now;
            _lastWeatherReactionUtc = now;
            _lastReactedWeatherKind = weather.Kind;
            return weatherReaction;
        }

        // Reset tracked weather kind when skies clear so the next storm/rain/snow triggers promptly.
        if (!WmoWeatherMapper.IsPrecipitating(weather) && !WmoWeatherMapper.IsThunderstorm(weather.Kind))
        {
            _lastReactedWeatherKind = WeatherKind.Unknown;
        }

        return AmbientReaction.None;
    }

    public void Reset()
    {
        AlertEvaluator.Reset();
        LastAlerts = Array.Empty<SystemAlert>();
        _lastReactionUtc = null;
        _lastWeatherReactionUtc = null;
        _lastReactedWeatherKind = WeatherKind.Unknown;
    }

    public static bool IsAotSkin(string? skinId) =>
        !string.IsNullOrWhiteSpace(skinId) &&
        skinId.TrimStart().StartsWith("aot", StringComparison.OrdinalIgnoreCase);

    public static bool IsWarcraftSkin(string? skinId) =>
        !string.IsNullOrWhiteSpace(skinId) &&
        skinId.TrimStart().StartsWith("wc", StringComparison.OrdinalIgnoreCase);

    private bool IsOnGlobalCooldown(DateTimeOffset now)
    {
        if (_lastReactionUtc is null)
        {
            return false;
        }

        double elapsed = (now - _lastReactionUtc.Value).TotalSeconds;
        return elapsed >= 0.0 && elapsed < GlobalCooldownSec - 1e-6;
    }

    private static AmbientReaction? TryCreateSystemReaction(
        IReadOnlyList<SystemAlert> alerts,
        bool isAot,
        bool isWc,
        PxPoint anchorPx)
    {
        if (alerts.Count == 0)
        {
            return null;
        }

        if (ContainsAlert(alerts, SystemAlert.AcConnected))
        {
            VfxEvent vfx = isAot
                ? new VfxEvent(
                    VfxKind.Lightning,
                    Source: "ambient.ac_connected",
                    OriginPx: anchorPx,
                    TargetPx: anchorPx,
                    AccentArgb: 0xFFFFD54Fu,
                    DurationSec: 1.0,
                    Priority: VfxPriority.Normal,
                    Intensity: 0.9,
                    CustomEffectId: "aot.transform_lightning")
                : new VfxEvent(
                    VfxKind.Aura,
                    Source: "ambient.ac_connected",
                    OriginPx: anchorPx,
                    TargetPx: anchorPx,
                    AccentArgb: isWc ? 0xFFFF6D00u : 0xFFFFEA00u,
                    DurationSec: 1.2,
                    Priority: VfxPriority.Normal,
                    Intensity: 1.0,
                    CustomEffectId: isWc ? "wc.cataclysm" : "dbz.ki_aura");

            return new AmbientReaction(
                Kind: AmbientReactionKind.PowerChargeBurst,
                Message: isAot
                    ? "전원 연결! 입체기동 가스 완전 충전!"
                    : (isWc ? "전원 연결! 고대 마력이 폭주한다!" : "전원 연결! 초사이어인 파워 충전!"),
                SuggestedIntent: CharacterIntent.Charge,
                SuggestedVfx: vfx,
                SfxKey: isAot ? "sfx_aot_transform" : (isWc ? "sfx_wc_dragon_roar" : "sfx_dbz_charge"),
                DurationSec: 3.0);
        }

        if (ContainsAlert(alerts, SystemAlert.CpuHigh))
        {
            VfxEvent vfx = isAot
                ? new VfxEvent(
                    VfxKind.SteamBurst,
                    Source: "ambient.cpu_high",
                    OriginPx: anchorPx,
                    TargetPx: anchorPx,
                    AccentArgb: 0xFFCFD8DCu,
                    DurationSec: 0.9,
                    Priority: VfxPriority.Ambient,
                    Intensity: 0.85,
                    CustomEffectId: "aot.steam_burst")
                : new VfxEvent(
                    VfxKind.Aura,
                    Source: "ambient.cpu_high",
                    OriginPx: anchorPx,
                    TargetPx: anchorPx,
                    AccentArgb: isWc ? 0xFFFF5722u : 0xFFFF9100u,
                    DurationSec: 1.1,
                    Priority: VfxPriority.Ambient,
                    Intensity: 0.9,
                    CustomEffectId: isWc ? "wc.deep_breath" : "dbz.ki_aura");

            return new AmbientReaction(
                Kind: AmbientReactionKind.CpuOverheat,
                Message: isAot
                    ? "CPU 과열! 거인의 증기가 뿜어져 나온다!"
                    : (isWc ? "CPU 과열! 용의 분노가 끓어오른다!" : "CPU 폭주! 전투력이 급상승 중!"),
                SuggestedIntent: isAot ? CharacterIntent.Sweat : CharacterIntent.Charge,
                SuggestedVfx: vfx,
                SfxKey: isAot ? "sfx_aot_gas" : (isWc ? "sfx_wc_dragon_roar" : "sfx_dbz_aura"),
                DurationSec: 4.0);
        }

        if (ContainsAlert(alerts, SystemAlert.MemoryHigh))
        {
            VfxEvent vfx = new(
                VfxKind.SteamBurst,
                Source: "ambient.memory_high",
                OriginPx: anchorPx,
                TargetPx: anchorPx,
                AccentArgb: 0xFFB0BEC5u,
                DurationSec: 0.7,
                Priority: VfxPriority.Ambient,
                Intensity: 0.65);

            return new AmbientReaction(
                Kind: AmbientReactionKind.MemoryHeavy,
                Message: isAot
                    ? "메모리가 무겁다... 장비가 버거워!"
                    : (isWc ? "마나 소모가 너무 크다...!" : "메모리 부하가 높아 숨이 차네..."),
                SuggestedIntent: CharacterIntent.Tired,
                SuggestedVfx: vfx,
                SfxKey: isAot ? "sfx_aot_collapse" : (isWc ? "sfx_wc_banshee_wail" : "sfx_dbz_aura"),
                DurationSec: 4.0);
        }

        bool batteryCritical = ContainsAlert(alerts, SystemAlert.BatteryCritical);
        if (batteryCritical || ContainsAlert(alerts, SystemAlert.BatteryLow))
        {
            return new AmbientReaction(
                Kind: AmbientReactionKind.LowBatteryTired,
                Message: batteryCritical
                    ? (isAot ? "배터리 위급! 휴식이 필요해..." : (isWc ? "마력이 고갈된다...!" : "배터리가 바닥이야... 잠시 쉬어야겠어..."))
                    : (isAot ? "배터리 부족! 가스를 아껴야 해." : (isWc ? "어둠의 기운이 약해진다..." : "배터리가 얼마 안 남았어... 힘이 빠진다...")),
                SuggestedIntent: batteryCritical ? CharacterIntent.Sleep : CharacterIntent.Tired,
                SuggestedVfx: null,
                SfxKey: isAot ? "sfx_aot_collapse" : (isWc ? "sfx_wc_banshee_wail" : null),
                DurationSec: 5.0);
        }

        return null;
    }

    private AmbientReaction? TryCreateWeatherReaction(
        WeatherState weather,
        DateTimeOffset now,
        bool isAot,
        bool isWc,
        PxPoint anchorPx,
        bool lightningTriggered)
    {
        bool isStorm = WmoWeatherMapper.IsThunderstorm(weather.Kind);
        bool isSnow = WmoWeatherMapper.IsSnowLike(weather.Kind) && weather.Intensity > 0.01;
        bool isRain = !isStorm && WmoWeatherMapper.IsRainLike(weather.Kind) && weather.Intensity > 0.01;

        if (!isStorm && !isSnow && !isRain)
        {
            return null;
        }

        bool weatherKindChanged = _lastReactedWeatherKind != weather.Kind;
        bool repeatReady = _lastWeatherReactionUtc is null ||
                           (now - _lastWeatherReactionUtc.Value).TotalSeconds >= WeatherRepeatIntervalSec - 1e-6;

        // Lightning triggers can startle immediately once global cooldown is clear.
        bool allowReaction = weatherKindChanged || repeatReady || (isStorm && lightningTriggered);
        if (!allowReaction)
        {
            return null;
        }

        if (isStorm)
        {
            VfxEvent vfx = new(
                VfxKind.Lightning,
                Source: "ambient.thunderstorm",
                OriginPx: anchorPx,
                TargetPx: anchorPx,
                AccentArgb: isWc ? 0xFF39FF14u : 0xFFE1F5FEu,
                DurationSec: 0.45,
                Priority: VfxPriority.Ambient,
                Intensity: 0.75);

            return new AmbientReaction(
                Kind: AmbientReactionKind.ThunderStartle,
                Message: isAot ? "번개다! 거인화 섬광인가?!" : (isWc ? "폭풍이 몰아친다!" : "으악! 엄청난 번개야!"),
                SuggestedIntent: CharacterIntent.Alert,
                SuggestedVfx: vfx,
                SfxKey: isAot ? "sfx_aot_transform" : (isWc ? "sfx_wc_fel_slash" : "sfx_dbz_lightning"),
                DurationSec: 2.5);
        }

        if (isSnow)
        {
            VfxEvent vfx = VfxEvent.Spark(
                anchorPx,
                source: "ambient.snow",
                accentArgb: 0xFFE3F2FDu,
                durationSec: 0.45);

            return new AmbientReaction(
                Kind: AmbientReactionKind.SnowPlay,
                Message: isAot ? "눈이 쌓인다! 창틀이 미끄럽겠군." : (isWc ? "노스렌드의 눈보라가 느껴지는군..." : "와! 눈이 펑펑 내린다!"),
                SuggestedIntent: CharacterIntent.Cheer,
                SuggestedVfx: vfx,
                SfxKey: isAot ? "sfx_aot_wire" : (isWc ? "sfx_wc_banshee_wail" : "sfx_dbz_teleport"),
                DurationSec: 3.0);
        }

        // Rain / Drizzle / FreezingRain
        bool heavy = WmoWeatherMapper.IsHeavyRain(weather);
        return new AmbientReaction(
            Kind: AmbientReactionKind.RainShelter,
            Message: heavy
                ? (isAot ? "폭우다! 망토를 여며야 해." : (isWc ? "거센 폭우군. 날개를 접어야겠어." : "폭우가 쏟아지네! 비 좀 피하자!"))
                : (isAot ? "비가 내리기 시작했군." : (isWc ? "어두운 빗방울이 떨어지는군." : "비가 오네~ 창가에서 비 구경 중!")),
            SuggestedIntent: heavy ? CharacterIntent.Sweat : CharacterIntent.Sit,
            SuggestedVfx: null,
            SfxKey: isAot ? "sfx_aot_gas" : (isWc ? "sfx_wc_fel_slash" : "sfx_dbz_aura"),
            DurationSec: 3.0);
    }

    private static bool ContainsAlert(IReadOnlyList<SystemAlert> alerts, SystemAlert target)
    {
        for (int i = 0; i < alerts.Count; i++)
        {
            if (alerts[i] == target)
            {
                return true;
            }
        }

        return false;
    }
}
