namespace DesktopCompanion.Core.Contracts;

/// <summary>
/// High-level weather condition categories mapped from WMO weather codes.
/// </summary>
public enum WeatherKind
{
    Unknown = 0,
    Clear = 1,
    PartlyCloudy = 2,
    Overcast = 3,
    Fog = 4,
    Drizzle = 5,
    Rain = 6,
    FreezingRain = 7,
    Snow = 8,
    Thunderstorm = 9,
    Hail = 10
}

/// <summary>
/// Provenance of the current weather reading.
/// </summary>
public enum WeatherSource
{
    Live = 0,
    Cached = 1,
    Simulated = 2
}

/// <summary>
/// Weather state contract shared across Stage 2 weather rendering and character reactions.
/// </summary>
public sealed record WeatherState(
    WeatherKind Kind,
    int WmoCode,
    double Intensity,
    double TemperatureC,
    double PrecipitationMmH,
    double SnowfallCmH,
    double CloudCoverPct,
    double WindSpeedKmh,
    double WindDirectionDeg,
    bool IsDay,
    string LocationLabel,
    double Latitude,
    double Longitude,
    DateTimeOffset ObservedAt,
    DateTimeOffset FetchedAt,
    WeatherSource Source,
    bool IsStale)
{
    public static WeatherState ClearDefault { get; } = new(
        WeatherKind.Clear,
        WmoCode: 0,
        Intensity: 0.0,
        TemperatureC: 20.0,
        PrecipitationMmH: 0.0,
        SnowfallCmH: 0.0,
        CloudCoverPct: 0.0,
        WindSpeedKmh: 0.0,
        WindDirectionDeg: 0.0,
        IsDay: true,
        LocationLabel: "Seoul",
        Latitude: 37.5665,
        Longitude: 126.9780,
        ObservedAt: DateTimeOffset.UnixEpoch,
        FetchedAt: DateTimeOffset.UnixEpoch,
        Source: WeatherSource.Simulated,
        IsStale: false);
}

/// <summary>
/// Battery and power status snapshot.
/// </summary>
public readonly record struct BatteryInfo(
    bool HasBattery,
    int Percent,
    bool OnAc,
    bool IsCharging,
    bool SaverOn,
    int? SecondsRemaining);

/// <summary>
/// System resource telemetry snapshot for Stage 2 ambient reactions and Stage 3 triggers.
/// </summary>
public sealed record SystemMetrics(
    DateTimeOffset TimestampUtc,
    double CpuPercent,
    double CpuPercentRaw,
    double MemoryLoadPercent,
    ulong MemoryAvailableBytes,
    ulong MemoryTotalBytes,
    BatteryInfo Battery,
    TimeSpan UserIdleDuration)
{
    public static SystemMetrics Empty { get; } = new(
        DateTimeOffset.UnixEpoch,
        0.0,
        0.0,
        0.0,
        0UL,
        0UL,
        new BatteryInfo(false, -1, true, false, false, null),
        TimeSpan.Zero);
}

/// <summary>
/// Edge-triggered system telemetry alerts emitted after hysteresis filtering.
/// </summary>
public enum SystemAlert
{
    CpuHigh,
    CpuNormal,
    MemoryHigh,
    MemoryNormal,
    BatteryLow,
    BatteryCritical,
    BatteryOk,
    AcConnected,
    AcDisconnected,
    UserIdle,
    UserReturned
}
