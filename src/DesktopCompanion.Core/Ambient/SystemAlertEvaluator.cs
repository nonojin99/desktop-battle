using DesktopCompanion.Core.Config;
using DesktopCompanion.Core.Contracts;

namespace DesktopCompanion.Core.Ambient;

/// <summary>
/// Hysteresis and cooldown state machine evaluating 1Hz <see cref="SystemMetrics"/> snapshots
/// into clean edge-triggered <see cref="SystemAlert"/> events without rapid flip-flopping or spam.
/// </summary>
public sealed class SystemAlertEvaluator
{
    public const double DefaultCpuHighThreshold = 85.0;
    public const double DefaultCpuReleaseDelta = 15.0;
    public const double DefaultMemoryHighThreshold = 85.0;
    public const double DefaultMemoryReleaseDelta = 10.0;
    public const int DefaultBatteryLowThreshold = 20;
    public const int DefaultBatteryCriticalThreshold = 10;
    public const int DefaultBatteryReleaseDelta = 5;
    public const double DefaultSustainedDurationSec = 5.0;
    public const double DefaultAlertCooldownSec = 45.0;

    private readonly Dictionary<SystemAlert, DateTimeOffset> _lastAlertUtc = new();
    private readonly List<SystemAlert> _emitted = new(8);

    private DateTimeOffset? _cpuHighSinceUtc;
    private DateTimeOffset? _memoryHighSinceUtc;

    public double CpuHighThreshold { get; set; }
    public double CpuReleaseDelta { get; set; }
    public double MemoryHighThreshold { get; set; }
    public double MemoryReleaseDelta { get; set; }
    public int BatteryLowThreshold { get; set; }
    public int BatteryCriticalThreshold { get; set; }
    public int BatteryReleaseDelta { get; set; }
    public double SustainedDurationSec { get; set; }
    public double AlertCooldownSec { get; set; }
    public TimeSpan UserIdleThreshold { get; set; } = TimeSpan.FromMinutes(5);

    public bool HasInitialSample { get; private set; }
    public bool IsCpuHigh { get; private set; }
    public bool IsMemoryHigh { get; private set; }
    public bool IsBatteryLow { get; private set; }
    public bool IsBatteryCritical { get; private set; }
    public bool IsOnAc { get; private set; }
    public bool IsUserIdle { get; private set; }

    public SystemAlertEvaluator(
        double cpuHighThreshold = DefaultCpuHighThreshold,
        double memoryHighThreshold = DefaultMemoryHighThreshold,
        int batteryLowThreshold = DefaultBatteryLowThreshold,
        int batteryCriticalThreshold = DefaultBatteryCriticalThreshold,
        double sustainedDurationSec = DefaultSustainedDurationSec,
        double alertCooldownSec = DefaultAlertCooldownSec)
    {
        CpuHighThreshold = Math.Clamp(cpuHighThreshold, 30.0, 99.0);
        CpuReleaseDelta = DefaultCpuReleaseDelta;
        MemoryHighThreshold = Math.Clamp(memoryHighThreshold, 30.0, 99.0);
        MemoryReleaseDelta = DefaultMemoryReleaseDelta;
        BatteryLowThreshold = Math.Clamp(batteryLowThreshold, 5, 60);
        BatteryCriticalThreshold = Math.Clamp(batteryCriticalThreshold, 2, BatteryLowThreshold);
        BatteryReleaseDelta = DefaultBatteryReleaseDelta;
        SustainedDurationSec = Math.Max(0.0, sustainedDurationSec);
        AlertCooldownSec = Math.Max(0.0, alertCooldownSec);
    }

    public SystemAlertEvaluator(AmbientSettings settings)
        : this(
            settings?.CpuHighThreshold ?? DefaultCpuHighThreshold,
            settings?.MemoryHighThreshold ?? DefaultMemoryHighThreshold,
            settings?.BatteryLowThreshold ?? DefaultBatteryLowThreshold,
            settings?.BatteryCriticalThreshold ?? DefaultBatteryCriticalThreshold,
            DefaultSustainedDurationSec,
            settings?.AlertCooldownSeconds ?? DefaultAlertCooldownSec)
    {
    }

    public void ApplySettings(AmbientSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        CpuHighThreshold = Math.Clamp(settings.CpuHighThreshold, 30.0, 99.0);
        MemoryHighThreshold = Math.Clamp(settings.MemoryHighThreshold, 30.0, 99.0);
        BatteryLowThreshold = Math.Clamp(settings.BatteryLowThreshold, 5, 60);
        BatteryCriticalThreshold = Math.Clamp(settings.BatteryCriticalThreshold, 2, BatteryLowThreshold);
        AlertCooldownSec = Math.Clamp(settings.AlertCooldownSeconds, 0.0, 600.0);
    }

    /// <summary>
    /// Evaluates a single telemetry snapshot and returns any edge-triggered <see cref="SystemAlert"/> values.
    /// </summary>
    public IReadOnlyList<SystemAlert> Evaluate(SystemMetrics metrics)
    {
        ArgumentNullException.ThrowIfNull(metrics);

        _emitted.Clear();
        DateTimeOffset now = metrics.TimestampUtc;

        EvaluateCpu(metrics.CpuPercent, now);
        EvaluateMemory(metrics.MemoryLoadPercent, now);
        EvaluateBattery(metrics.Battery, now);
        EvaluateAcEdge(metrics.Battery, now);
        EvaluateUserIdle(metrics.UserIdleDuration, now);

        HasInitialSample = true;
        return _emitted;
    }

    public void Reset()
    {
        _lastAlertUtc.Clear();
        _emitted.Clear();
        _cpuHighSinceUtc = null;
        _memoryHighSinceUtc = null;
        HasInitialSample = false;
        IsCpuHigh = false;
        IsMemoryHigh = false;
        IsBatteryLow = false;
        IsBatteryCritical = false;
        IsOnAc = false;
        IsUserIdle = false;
    }

    private void EvaluateCpu(double cpuPercent, DateTimeOffset now)
    {
        double cpu = double.IsFinite(cpuPercent) ? Math.Clamp(cpuPercent, 0.0, 100.0) : 0.0;
        double releaseThreshold = Math.Max(0.0, CpuHighThreshold - CpuReleaseDelta);

        if (!IsCpuHigh)
        {
            if (cpu >= CpuHighThreshold)
            {
                _cpuHighSinceUtc ??= now;
                double elapsedSec = (now - _cpuHighSinceUtc.Value).TotalSeconds;
                if (elapsedSec >= SustainedDurationSec - 1e-6)
                {
                    IsCpuHigh = true;
                    _cpuHighSinceUtc = null;
                    TryEmitWithCooldown(SystemAlert.CpuHigh, now);
                }
            }
            else
            {
                _cpuHighSinceUtc = null;
            }
        }
        else if (cpu <= releaseThreshold)
        {
            IsCpuHigh = false;
            _cpuHighSinceUtc = null;
            _emitted.Add(SystemAlert.CpuNormal);
        }
    }

    private void EvaluateMemory(double memoryPercent, DateTimeOffset now)
    {
        double mem = double.IsFinite(memoryPercent) ? Math.Clamp(memoryPercent, 0.0, 100.0) : 0.0;
        double releaseThreshold = Math.Max(0.0, MemoryHighThreshold - MemoryReleaseDelta);

        if (!IsMemoryHigh)
        {
            if (mem >= MemoryHighThreshold)
            {
                _memoryHighSinceUtc ??= now;
                double elapsedSec = (now - _memoryHighSinceUtc.Value).TotalSeconds;
                if (elapsedSec >= SustainedDurationSec - 1e-6)
                {
                    IsMemoryHigh = true;
                    _memoryHighSinceUtc = null;
                    TryEmitWithCooldown(SystemAlert.MemoryHigh, now);
                }
            }
            else
            {
                _memoryHighSinceUtc = null;
            }
        }
        else if (mem <= releaseThreshold)
        {
            IsMemoryHigh = false;
            _memoryHighSinceUtc = null;
            _emitted.Add(SystemAlert.MemoryNormal);
        }
    }

    private void EvaluateBattery(BatteryInfo battery, DateTimeOffset now)
    {
        if (!battery.HasBattery || battery.Percent < 0)
        {
            if (IsBatteryLow || IsBatteryCritical)
            {
                IsBatteryLow = false;
                IsBatteryCritical = false;
                _emitted.Add(SystemAlert.BatteryOk);
            }

            return;
        }

        int releaseLevel = Math.Min(100, BatteryLowThreshold + BatteryReleaseDelta);
        bool isDischargingLow = !battery.IsCharging && !battery.OnAc && battery.Percent <= BatteryLowThreshold;
        bool isDischargingCritical = !battery.IsCharging && !battery.OnAc && battery.Percent <= BatteryCriticalThreshold;
        bool isRecovered = battery.IsCharging || battery.OnAc || battery.Percent >= releaseLevel;

        if (isDischargingLow && !IsBatteryLow)
        {
            IsBatteryLow = true;
            TryEmitWithCooldown(SystemAlert.BatteryLow, now);
        }

        if (isDischargingCritical && !IsBatteryCritical)
        {
            IsBatteryCritical = true;
            TryEmitWithCooldown(SystemAlert.BatteryCritical, now);
        }

        if (isRecovered && (IsBatteryLow || IsBatteryCritical))
        {
            IsBatteryLow = false;
            IsBatteryCritical = false;
            _emitted.Add(SystemAlert.BatteryOk);
        }
    }

    private void EvaluateAcEdge(BatteryInfo battery, DateTimeOffset now)
    {
        bool currentAc = battery.OnAc;
        if (!HasInitialSample)
        {
            // Seed initial AC state without emitting a false plug/unplug alert on startup.
            IsOnAc = currentAc;
            return;
        }

        if (currentAc == IsOnAc)
        {
            return;
        }

        IsOnAc = currentAc;
        SystemAlert edge = currentAc ? SystemAlert.AcConnected : SystemAlert.AcDisconnected;
        TryEmitWithCooldown(edge, now);
    }

    private void EvaluateUserIdle(TimeSpan idleDuration, DateTimeOffset now)
    {
        if (UserIdleThreshold <= TimeSpan.Zero)
        {
            return;
        }

        if (!IsUserIdle && idleDuration >= UserIdleThreshold)
        {
            IsUserIdle = true;
            TryEmitWithCooldown(SystemAlert.UserIdle, now);
        }
        else if (IsUserIdle && idleDuration < TimeSpan.FromSeconds(5))
        {
            IsUserIdle = false;
            _emitted.Add(SystemAlert.UserReturned);
        }
    }

    private void TryEmitWithCooldown(SystemAlert alert, DateTimeOffset now)
    {
        if (_lastAlertUtc.TryGetValue(alert, out DateTimeOffset lastUtc))
        {
            double elapsed = (now - lastUtc).TotalSeconds;
            if (elapsed >= 0.0 && elapsed < AlertCooldownSec - 1e-6)
            {
                return;
            }
        }

        _lastAlertUtc[alert] = now;
        _emitted.Add(alert);
    }
}
