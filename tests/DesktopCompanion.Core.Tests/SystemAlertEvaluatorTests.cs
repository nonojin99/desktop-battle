using DesktopCompanion.Core.Ambient;
using DesktopCompanion.Core.Contracts;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class SystemAlertEvaluatorTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    private static SystemMetrics MakeMetrics(
        double secOffset,
        double cpu = 15.0,
        double memory = 40.0,
        bool hasBattery = true,
        int batteryPct = 80,
        bool onAc = true,
        bool isCharging = false) =>
        new(
            TimestampUtc: T0.AddSeconds(secOffset),
            CpuPercent: cpu,
            CpuPercentRaw: cpu,
            MemoryLoadPercent: memory,
            MemoryAvailableBytes: 8_000_000_000UL,
            MemoryTotalBytes: 16_000_000_000UL,
            Battery: new BatteryInfo(hasBattery, batteryPct, onAc, isCharging, false, null),
            UserIdleDuration: TimeSpan.Zero);

    [Fact]
    public void CpuHigh_Requires5sContinuousThresholdAndHysteresisReleaseAtMinus15Pct()
    {
        var eval = new SystemAlertEvaluator(cpuHighThreshold: 85.0, alertCooldownSec: 45.0);

        // 4 seconds at 90% is not enough yet (< 5s).
        for (int s = 0; s <= 4; s++)
        {
            Assert.DoesNotContain(SystemAlert.CpuHigh, eval.Evaluate(MakeMetrics(s, cpu: 90.0)));
        }

        // At t = 5s (5s continuous >= 85%) -> fires CpuHigh!
        Assert.Contains(SystemAlert.CpuHigh, eval.Evaluate(MakeMetrics(5, cpu: 90.0)));
        Assert.True(eval.IsCpuHigh);

        // Dropping to 75% (inside deadband 70..85%) must NOT release CpuHigh.
        Assert.Empty(eval.Evaluate(MakeMetrics(6, cpu: 75.0)));
        Assert.True(eval.IsCpuHigh);

        // Dropping to 70% (<= 85 - 15) releases CpuNormal.
        Assert.Contains(SystemAlert.CpuNormal, eval.Evaluate(MakeMetrics(7, cpu: 70.0)));
        Assert.False(eval.IsCpuHigh);

        // Brief spike < 5s then dip resets timer and does NOT trigger.
        eval.Evaluate(MakeMetrics(60, cpu: 92.0));
        eval.Evaluate(MakeMetrics(63, cpu: 92.0));
        eval.Evaluate(MakeMetrics(64, cpu: 50.0)); // reset
        Assert.DoesNotContain(SystemAlert.CpuHigh, eval.Evaluate(MakeMetrics(67, cpu: 92.0)));
    }

    [Fact]
    public void MemoryHigh_Requires5sContinuousAndReleasesAtMinus10PctWithCooldown()
    {
        var eval = new SystemAlertEvaluator(memoryHighThreshold: 85.0, alertCooldownSec: 45.0);

        // 0..4s: not triggered yet.
        for (int s = 0; s < 5; s++)
        {
            Assert.DoesNotContain(SystemAlert.MemoryHigh, eval.Evaluate(MakeMetrics(s, memory: 88.0)));
        }

        // 5s -> triggers MemoryHigh.
        Assert.Contains(SystemAlert.MemoryHigh, eval.Evaluate(MakeMetrics(5, memory: 88.0)));
        Assert.True(eval.IsMemoryHigh);

        // 78% stays active (deadband 75..85%).
        Assert.Empty(eval.Evaluate(MakeMetrics(6, memory: 78.0)));
        Assert.True(eval.IsMemoryHigh);

        // 75% releases MemoryNormal.
        Assert.Contains(SystemAlert.MemoryNormal, eval.Evaluate(MakeMetrics(7, memory: 75.0)));
        Assert.False(eval.IsMemoryHigh);

        // Re-entering high memory within 45s cooldown must NOT re-emit MemoryHigh.
        eval.Evaluate(MakeMetrics(10, memory: 90.0));
        Assert.DoesNotContain(SystemAlert.MemoryHigh, eval.Evaluate(MakeMetrics(16, memory: 90.0)));

        // Release and wait past cooldown (>= 5 + 45 = 50s) -> can fire again!
        eval.Evaluate(MakeMetrics(20, memory: 60.0));
        eval.Evaluate(MakeMetrics(52, memory: 90.0));
        Assert.Contains(SystemAlert.MemoryHigh, eval.Evaluate(MakeMetrics(58, memory: 90.0)));
    }

    [Fact]
    public void BatteryLow_TriggersWhenDischargingAndReleasesOnChargingOrHysteresisPlus5()
    {
        var eval = new SystemAlertEvaluator(batteryLowThreshold: 20, batteryCriticalThreshold: 10, alertCooldownSec: 45.0);

        // Startup sample on AC -> no alert.
        Assert.Empty(eval.Evaluate(MakeMetrics(0, batteryPct: 80, onAc: true, isCharging: false)));

        // Unplug AC at 20% -> AcDisconnected + BatteryLow.
        IReadOnlyList<SystemAlert> alerts1 = eval.Evaluate(MakeMetrics(10, batteryPct: 20, onAc: false, isCharging: false));
        Assert.Contains(SystemAlert.AcDisconnected, alerts1);
        Assert.Contains(SystemAlert.BatteryLow, alerts1);
        Assert.True(eval.IsBatteryLow);

        // 23% still discharging -> inside deadband (20..25), stays low.
        Assert.Empty(eval.Evaluate(MakeMetrics(20, batteryPct: 23, onAc: false, isCharging: false)));
        Assert.True(eval.IsBatteryLow);

        // Plug in AC & charging -> AcConnected + BatteryOk.
        IReadOnlyList<SystemAlert> alerts2 = eval.Evaluate(MakeMetrics(30, batteryPct: 23, onAc: true, isCharging: true));
        Assert.Contains(SystemAlert.AcConnected, alerts2);
        Assert.Contains(SystemAlert.BatteryOk, alerts2);
        Assert.False(eval.IsBatteryLow);
    }

    [Fact]
    public void AcEdgeDetection_IgnoresStartupSampleAndRespectsCooldown()
    {
        var eval = new SystemAlertEvaluator(alertCooldownSec: 45.0);

        // First sample on battery -> must NOT falsely fire AcDisconnected on launch!
        Assert.Empty(eval.Evaluate(MakeMetrics(0, batteryPct: 75, onAc: false, isCharging: false)));

        // Plugging in at t=5 -> fires AcConnected.
        Assert.Contains(SystemAlert.AcConnected, eval.Evaluate(MakeMetrics(5, batteryPct: 75, onAc: true, isCharging: true)));

        // Unplugging at t=10 -> fires AcDisconnected.
        Assert.Contains(SystemAlert.AcDisconnected, eval.Evaluate(MakeMetrics(10, batteryPct: 75, onAc: false, isCharging: false)));

        // Plugging in again at t=20 (within 45s of t=5) -> suppressed by AcConnected cooldown!
        Assert.DoesNotContain(SystemAlert.AcConnected, eval.Evaluate(MakeMetrics(20, batteryPct: 75, onAc: true, isCharging: true)));

        // Unplugging at t=55 -> past t=10 + 45s cooldown -> fires AcDisconnected again.
        Assert.Contains(SystemAlert.AcDisconnected, eval.Evaluate(MakeMetrics(56, batteryPct: 75, onAc: false, isCharging: false)));
    }
}
