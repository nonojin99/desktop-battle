using DesktopCompanion.Core.Ambient;
using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Core.Weather;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class AmbientDirectorTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    private static SystemMetrics MakeMetrics(
        double secOffset,
        double cpu = 10.0,
        double memory = 40.0,
        bool hasBattery = true,
        int batteryPct = 85,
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
    public void Evaluate_AcPlugInProducesSkinAwarePowerChargeBurstForDbzVsAot()
    {
        WeatherState clear = WeatherState.ClearDefault;

        // DBZ skin
        var dbzDirector = new AmbientDirector(globalCooldownSec: 20.0);
        Assert.Equal(AmbientReactionKind.None, dbzDirector.Evaluate(clear, MakeMetrics(0, onAc: false), "dbz_goku_ssj").Kind);

        AmbientReaction dbzBurst = dbzDirector.Evaluate(clear, MakeMetrics(2, onAc: true, isCharging: true), "dbz_goku_ssj");
        Assert.Equal(AmbientReactionKind.PowerChargeBurst, dbzBurst.Kind);
        Assert.Equal(CharacterIntent.Charge, dbzBurst.SuggestedIntent);
        Assert.Equal("sfx_dbz_charge", dbzBurst.SfxKey);
        Assert.NotNull(dbzBurst.SuggestedVfx);
        Assert.Equal(VfxKind.Aura, dbzBurst.SuggestedVfx!.Kind);

        // AoT skin
        var aotDirector = new AmbientDirector(globalCooldownSec: 20.0);
        Assert.Equal(AmbientReactionKind.None, aotDirector.Evaluate(clear, MakeMetrics(0, onAc: false), "aot_scout_levi").Kind);

        AmbientReaction aotBurst = aotDirector.Evaluate(clear, MakeMetrics(2, onAc: true, isCharging: true), "aot_scout_levi");
        Assert.Equal(AmbientReactionKind.PowerChargeBurst, aotBurst.Kind);
        Assert.Equal("sfx_aot_transform", aotBurst.SfxKey);
        Assert.NotNull(aotBurst.SuggestedVfx);
        Assert.Equal(VfxKind.Lightning, aotBurst.SuggestedVfx!.Kind);
    }

    [Fact]
    public void Evaluate_TriggersCpuOverheatMemoryHeavyAndLowBatteryTiredReactions()
    {
        WeatherState clear = WeatherState.ClearDefault;
        var director = new AmbientDirector(
            new SystemAlertEvaluator(cpuHighThreshold: 85, memoryHighThreshold: 85, batteryLowThreshold: 20, alertCooldownSec: 45),
            globalCooldownSec: 20.0);

        // Sustained CPU >= 85% for 5s.
        for (int s = 0; s < 5; s++)
        {
            Assert.Equal(AmbientReactionKind.None, director.Evaluate(clear, MakeMetrics(s, cpu: 92.0), "dbz_goku_ssj").Kind);
        }

        AmbientReaction cpuReaction = director.Evaluate(clear, MakeMetrics(5, cpu: 92.0), "dbz_goku_ssj");
        Assert.Equal(AmbientReactionKind.CpuOverheat, cpuReaction.Kind);
        Assert.Equal("sfx_dbz_aura", cpuReaction.SfxKey);

        // Cool CPU and test sustained MemoryHigh after 20s global cooldown.
        director.Evaluate(clear, MakeMetrics(10, cpu: 30.0, memory: 40.0), "aot_scout_eren");
        director.Evaluate(clear, MakeMetrics(26, cpu: 30.0, memory: 90.0), "aot_scout_eren");
        AmbientReaction memReaction = director.Evaluate(clear, MakeMetrics(31, cpu: 30.0, memory: 90.0), "aot_scout_eren");
        Assert.Equal(AmbientReactionKind.MemoryHeavy, memReaction.Kind);
        Assert.Equal(CharacterIntent.Tired, memReaction.SuggestedIntent);
        Assert.Equal("sfx_aot_collapse", memReaction.SfxKey);

        // After another 20s cooldown, drop battery to 15% discharging -> LowBatteryTired.
        AmbientReaction lowBat = director.Evaluate(
            clear,
            MakeMetrics(55, cpu: 20.0, memory: 50.0, batteryPct: 15, onAc: false, isCharging: false),
            "dbz_goku_ssj");
        Assert.Equal(AmbientReactionKind.LowBatteryTired, lowBat.Kind);
        Assert.Equal(CharacterIntent.Tired, lowBat.SuggestedIntent);
    }

    [Fact]
    public void Evaluate_ProducesWeatherReactionsAndEnforcesGlobalCooldown()
    {
        var director = new AmbientDirector(globalCooldownSec: 20.0);

        WeatherState snow = WeatherSimulator.CreateSimulatedState(WeatherSimMode.Snow)!;
        AmbientReaction snowReaction = director.Evaluate(snow, MakeMetrics(0), "dbz_goku_ssj");
        Assert.Equal(AmbientReactionKind.SnowPlay, snowReaction.Kind);
        Assert.Equal(CharacterIntent.Cheer, snowReaction.SuggestedIntent);

        // Immediate transition to Thunderstorm within 20s global cooldown -> throttled to None!
        WeatherState storm = WeatherSimulator.CreateSimulatedState(WeatherSimMode.Thunderstorm)!;
        AmbientReaction throttled = director.Evaluate(storm, MakeMetrics(10), "dbz_goku_ssj", lightningTriggered: true);
        Assert.Equal(AmbientReactionKind.None, throttled.Kind);

        // Once 20s global cooldown elapses -> ThunderStartle fires!
        AmbientReaction startle = director.Evaluate(storm, MakeMetrics(21), "dbz_goku_ssj", lightningTriggered: true);
        Assert.Equal(AmbientReactionKind.ThunderStartle, startle.Kind);
        Assert.Equal(CharacterIntent.Alert, startle.SuggestedIntent);
        Assert.Equal("sfx_dbz_lightning", startle.SfxKey);

        // Transition to Rain after another 20s -> RainShelter fires!
        WeatherState rain = WeatherSimulator.CreateSimulatedState(WeatherSimMode.Rain)!;
        AmbientReaction shelter = director.Evaluate(rain, MakeMetrics(45), "aot_scout_mikasa");
        Assert.Equal(AmbientReactionKind.RainShelter, shelter.Kind);
        Assert.Equal("sfx_aot_gas", shelter.SfxKey);
    }
}
