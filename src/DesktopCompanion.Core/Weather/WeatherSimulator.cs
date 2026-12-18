using DesktopCompanion.Core.Contracts;

namespace DesktopCompanion.Core.Weather;

/// <summary>
/// Weather simulation override modes cycled via Ctrl+Alt+W or the system tray menu.
/// </summary>
public enum WeatherSimMode
{
    Live = 0,
    Clear = 1,
    Rain = 2,
    HeavyRain = 3,
    Snow = 4,
    Thunderstorm = 5,
    Off = 6
}

/// <summary>
/// Cycles weather simulation modes and synthesizes deterministic <see cref="WeatherState"/>
/// snapshots when overridden from live data.
/// </summary>
public sealed class WeatherSimulator
{
    private static readonly WeatherSimMode[] CycleOrder =
    {
        WeatherSimMode.Live,
        WeatherSimMode.Clear,
        WeatherSimMode.Rain,
        WeatherSimMode.HeavyRain,
        WeatherSimMode.Snow,
        WeatherSimMode.Thunderstorm,
        WeatherSimMode.Off
    };

    public WeatherSimMode Mode { get; private set; }

    public bool IsLive => Mode == WeatherSimMode.Live;

    public bool IsOff => Mode == WeatherSimMode.Off;

    public bool IsSimulated => Mode != WeatherSimMode.Live && Mode != WeatherSimMode.Off;

    public WeatherSimulator(WeatherSimMode initialMode = WeatherSimMode.Live)
    {
        Mode = Enum.IsDefined(initialMode) ? initialMode : WeatherSimMode.Live;
    }

    public WeatherSimulator(string? modeName)
    {
        Mode = ParseMode(modeName, WeatherSimMode.Live);
    }

    /// <summary>
    /// Advances to the next mode in <see cref="WeatherSimMode"/> order, wrapping from <see cref="WeatherSimMode.Off"/> back to <see cref="WeatherSimMode.Live"/>.
    /// </summary>
    public WeatherSimMode CycleNext()
    {
        int idx = Array.IndexOf(CycleOrder, Mode);
        int nextIdx = (idx + 1) % CycleOrder.Length;
        Mode = CycleOrder[nextIdx];
        return Mode;
    }

    public void SetMode(WeatherSimMode mode)
    {
        if (Enum.IsDefined(mode))
        {
            Mode = mode;
        }
    }

    public bool TrySetMode(string? modeName)
    {
        if (TryParseMode(modeName, out WeatherSimMode parsed))
        {
            Mode = parsed;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Resolves the effective <see cref="WeatherState"/> for the current <see cref="Mode"/>.
    /// Returns <paramref name="liveState"/> (or <see cref="WeatherState.ClearDefault"/>) when <see cref="WeatherSimMode.Live"/>,
    /// an inactive clear state when <see cref="WeatherSimMode.Off"/>, or a synthetic state otherwise.
    /// </summary>
    public WeatherState Resolve(WeatherState? liveState = null, DateTimeOffset? now = null)
    {
        if (Mode == WeatherSimMode.Live)
        {
            return liveState ?? WeatherState.ClearDefault;
        }

        string label = liveState is not null && !string.IsNullOrWhiteSpace(liveState.LocationLabel)
            ? liveState.LocationLabel
            : "Seoul";
        double lat = liveState?.Latitude ?? 37.5665;
        double lon = liveState?.Longitude ?? 126.9780;

        return CreateSimulatedState(Mode, label, lat, lon, now) ?? WeatherState.ClearDefault;
    }

    /// <summary>
    /// Creates a synthetic <see cref="WeatherState"/> for a specific <see cref="WeatherSimMode"/>.
    /// Returns <see langword="null"/> for <see cref="WeatherSimMode.Live"/>.
    /// </summary>
    public static WeatherState? CreateSimulatedState(
        WeatherSimMode mode,
        string locationLabel = "Seoul",
        double latitude = 37.5665,
        double longitude = 126.9780,
        DateTimeOffset? now = null)
    {
        DateTimeOffset ts = now ?? DateTimeOffset.UtcNow;

        return mode switch
        {
            WeatherSimMode.Live => null,
            WeatherSimMode.Off => WmoWeatherMapper.Map(
                wmoCode: 0,
                temperatureC: 20.0,
                precipitationMmH: 0.0,
                windSpeedKmh: 0.0,
                isDay: true,
                cloudCoverPct: 0.0,
                windDirectionDeg: 0.0,
                locationLabel: locationLabel,
                latitude: latitude,
                longitude: longitude,
                observedAt: ts,
                fetchedAt: ts,
                source: WeatherSource.Simulated),
            WeatherSimMode.Clear => WmoWeatherMapper.Map(
                wmoCode: 0,
                temperatureC: 22.0,
                precipitationMmH: 0.0,
                windSpeedKmh: 6.0,
                isDay: true,
                cloudCoverPct: 10.0,
                windDirectionDeg: 210.0,
                locationLabel: locationLabel,
                latitude: latitude,
                longitude: longitude,
                observedAt: ts,
                fetchedAt: ts,
                source: WeatherSource.Simulated),
            WeatherSimMode.Rain => WmoWeatherMapper.Map(
                wmoCode: 63,
                temperatureC: 14.0,
                precipitationMmH: 5.2,
                windSpeedKmh: 18.0,
                isDay: true,
                cloudCoverPct: 85.0,
                windDirectionDeg: 240.0,
                locationLabel: locationLabel,
                latitude: latitude,
                longitude: longitude,
                observedAt: ts,
                fetchedAt: ts,
                source: WeatherSource.Simulated),
            WeatherSimMode.HeavyRain => WmoWeatherMapper.Map(
                wmoCode: 65,
                temperatureC: 12.0,
                precipitationMmH: 14.0,
                windSpeedKmh: 34.0,
                isDay: false,
                cloudCoverPct: 100.0,
                windDirectionDeg: 255.0,
                locationLabel: locationLabel,
                latitude: latitude,
                longitude: longitude,
                observedAt: ts,
                fetchedAt: ts,
                source: WeatherSource.Simulated),
            WeatherSimMode.Snow => WmoWeatherMapper.Map(
                wmoCode: 75,
                temperatureC: -3.0,
                precipitationMmH: 2.2,
                windSpeedKmh: 14.0,
                isDay: true,
                snowfallCmH: 2.4,
                cloudCoverPct: 90.0,
                windDirectionDeg: 315.0,
                locationLabel: locationLabel,
                latitude: latitude,
                longitude: longitude,
                observedAt: ts,
                fetchedAt: ts,
                source: WeatherSource.Simulated),
            WeatherSimMode.Thunderstorm => WmoWeatherMapper.Map(
                wmoCode: 95,
                temperatureC: 16.0,
                precipitationMmH: 12.0,
                windSpeedKmh: 42.0,
                isDay: false,
                cloudCoverPct: 100.0,
                windDirectionDeg: 270.0,
                locationLabel: locationLabel,
                latitude: latitude,
                longitude: longitude,
                observedAt: ts,
                fetchedAt: ts,
                source: WeatherSource.Simulated),
            _ => null
        };
    }

    public static WeatherSimMode ParseMode(string? modeName, WeatherSimMode fallback = WeatherSimMode.Live) =>
        TryParseMode(modeName, out WeatherSimMode parsed) ? parsed : fallback;

    public static bool TryParseMode(string? modeName, out WeatherSimMode mode)
    {
        if (string.IsNullOrWhiteSpace(modeName))
        {
            mode = WeatherSimMode.Live;
            return false;
        }

        string normalized = modeName.Trim().Replace("_", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal);

        switch (normalized.ToLowerInvariant())
        {
            case "live":
                mode = WeatherSimMode.Live;
                return true;
            case "clear":
            case "sunny":
                mode = WeatherSimMode.Clear;
                return true;
            case "rain":
                mode = WeatherSimMode.Rain;
                return true;
            case "heavyrain":
            case "downpour":
                mode = WeatherSimMode.HeavyRain;
                return true;
            case "snow":
            case "heavysnow":
                mode = WeatherSimMode.Snow;
                return true;
            case "thunderstorm":
            case "storm":
            case "thunder":
                mode = WeatherSimMode.Thunderstorm;
                return true;
            case "off":
            case "none":
            case "disabled":
                mode = WeatherSimMode.Off;
                return true;
            default:
                mode = WeatherSimMode.Live;
                return false;
        }
    }

    public static string GetDisplayLabel(WeatherSimMode mode) => mode switch
    {
        WeatherSimMode.Live => "실시간 (Live)",
        WeatherSimMode.Clear => "시뮬레이션: 맑음",
        WeatherSimMode.Rain => "시뮬레이션: 비",
        WeatherSimMode.HeavyRain => "시뮬레이션: 폭우",
        WeatherSimMode.Snow => "시뮬레이션: 폭설",
        WeatherSimMode.Thunderstorm => "시뮬레이션: 뇌우",
        WeatherSimMode.Off => "날씨 효과 끄기 (Off)",
        _ => "실시간 (Live)"
    };
}
