using DesktopCompanion.Core.Contracts;

namespace DesktopCompanion.Core.Weather;

/// <summary>
/// Maps Open-Meteo WMO weather codes (0..99) and meteorological measurements into
/// canonical <see cref="WeatherKind"/> and <see cref="WeatherState"/> values.
/// </summary>
public static class WmoWeatherMapper
{
    /// <summary>
    /// Maps an Open-Meteo WMO weather interpretation code (0..99) to <see cref="WeatherKind"/>.
    /// Returns <see cref="WeatherKind.Unknown"/> for unsupported or out-of-range codes.
    /// </summary>
    public static WeatherKind MapCode(int wmoCode) => wmoCode switch
    {
        0 => WeatherKind.Clear,
        1 or 2 => WeatherKind.PartlyCloudy,
        3 => WeatherKind.Overcast,
        45 or 48 => WeatherKind.Fog,
        >= 51 and <= 55 => WeatherKind.Drizzle,
        56 or 57 or 66 or 67 => WeatherKind.FreezingRain,
        (>= 61 and <= 65) or (>= 80 and <= 82) => WeatherKind.Rain,
        (>= 71 and <= 77) or 85 or 86 => WeatherKind.Snow,
        95 => WeatherKind.Thunderstorm,
        96 or 99 => WeatherKind.Hail,
        _ => WeatherKind.Unknown
    };

    /// <summary>
    /// Computes a clamped [0.0, 1.0] precipitation/visual intensity from WMO code and measured rates.
    /// </summary>
    public static double ComputePrecipitationIntensity(
        int wmoCode,
        WeatherKind kind,
        double precipitationMmH,
        double snowfallCmH = 0.0)
    {
        double precip = SanitizeNonNegative(precipitationMmH);
        double snow = SanitizeNonNegative(snowfallCmH);

        double baseline = wmoCode switch
        {
            0 or 1 or 2 or 3 => 0.0,
            45 => 0.35,
            48 => 0.45,
            51 => 0.20,
            52 or 53 => 0.35,
            54 or 55 => 0.50,
            56 or 66 => 0.40,
            57 or 67 => 0.70,
            61 or 80 => 0.35,
            62 or 63 or 81 => 0.65,
            64 or 65 or 82 => 0.95,
            71 or 77 or 85 => 0.35,
            72 or 73 => 0.65,
            74 or 75 or 76 or 86 => 0.95,
            95 => 0.85,
            96 => 0.90,
            99 => 1.00,
            _ => 0.0
        };

        double measured = kind switch
        {
            WeatherKind.Snow => Math.Max(snow / 2.5, precip / 5.0),
            WeatherKind.Clear or WeatherKind.PartlyCloudy or WeatherKind.Overcast or WeatherKind.Unknown =>
                precip > 0.0 ? precip / 8.0 : 0.0,
            WeatherKind.Fog => baseline,
            _ => precip / 8.0
        };

        return Math.Clamp(Math.Max(baseline, measured), 0.0, 1.0);
    }

    /// <summary>
    /// Builds a normalized <see cref="WeatherState"/> from raw Open-Meteo current measurements.
    /// </summary>
    public static WeatherState Map(
        int wmoCode,
        double temperatureC,
        double precipitationMmH,
        double windSpeedKmh,
        bool isDay = true,
        double snowfallCmH = 0.0,
        double cloudCoverPct = 0.0,
        double windDirectionDeg = 0.0,
        string locationLabel = "Seoul",
        double latitude = 37.5665,
        double longitude = 126.9780,
        DateTimeOffset? observedAt = null,
        DateTimeOffset? fetchedAt = null,
        WeatherSource source = WeatherSource.Live,
        bool isStale = false)
    {
        WeatherKind kind = MapCode(wmoCode);
        double safeTemp = double.IsFinite(temperatureC) ? Math.Clamp(temperatureC, -90.0, 65.0) : 20.0;
        double safePrecip = SanitizeNonNegative(precipitationMmH);
        double safeSnow = SanitizeNonNegative(snowfallCmH);
        double safeWind = SanitizeNonNegative(windSpeedKmh);
        double safeCloud = double.IsFinite(cloudCoverPct) ? Math.Clamp(cloudCoverPct, 0.0, 100.0) : 0.0;
        double safeWindDir = NormalizeAngleDeg(windDirectionDeg);
        double safeLat = double.IsFinite(latitude) ? Math.Clamp(latitude, -90.0, 90.0) : 37.5665;
        double safeLon = double.IsFinite(longitude) ? Math.Clamp(longitude, -180.0, 180.0) : 126.9780;
        string safeLabel = string.IsNullOrWhiteSpace(locationLabel) ? "Seoul" : locationLabel.Trim();

        double intensity = ComputePrecipitationIntensity(wmoCode, kind, safePrecip, safeSnow);

        DateTimeOffset fetched = fetchedAt ?? DateTimeOffset.UtcNow;
        DateTimeOffset observed = observedAt ?? fetched;

        return new WeatherState(
            Kind: kind,
            WmoCode: wmoCode,
            Intensity: intensity,
            TemperatureC: safeTemp,
            PrecipitationMmH: safePrecip,
            SnowfallCmH: safeSnow,
            CloudCoverPct: safeCloud,
            WindSpeedKmh: safeWind,
            WindDirectionDeg: safeWindDir,
            IsDay: isDay,
            LocationLabel: safeLabel,
            Latitude: safeLat,
            Longitude: safeLon,
            ObservedAt: observed,
            FetchedAt: fetched,
            Source: source,
            IsStale: isStale);
    }

    public static bool IsRainLike(WeatherKind kind) =>
        kind is WeatherKind.Drizzle
            or WeatherKind.Rain
            or WeatherKind.FreezingRain
            or WeatherKind.Thunderstorm
            or WeatherKind.Hail;

    public static bool IsSnowLike(WeatherKind kind) =>
        kind == WeatherKind.Snow;

    public static bool IsThunderstorm(WeatherKind kind) =>
        kind is WeatherKind.Thunderstorm or WeatherKind.Hail;

    public static bool IsCloudy(WeatherKind kind) =>
        kind is WeatherKind.PartlyCloudy or WeatherKind.Overcast;

    public static bool IsHeavyRain(WeatherState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return IsRainLike(state.Kind) && state.Intensity >= 0.75;
    }

    public static bool IsPrecipitating(WeatherState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return (IsRainLike(state.Kind) || IsSnowLike(state.Kind)) && state.Intensity > 0.01;
    }

    public static string GetKoreanLabel(WeatherKind kind, double intensity = 0.0) => kind switch
    {
        WeatherKind.Clear => "맑음",
        WeatherKind.PartlyCloudy => "구름 조금",
        WeatherKind.Overcast => "흐림",
        WeatherKind.Fog => "안개",
        WeatherKind.Drizzle => "이슬비",
        WeatherKind.FreezingRain => "어는 비",
        WeatherKind.Rain => intensity >= 0.75 ? "폭우" : "비",
        WeatherKind.Snow => intensity >= 0.75 ? "폭설" : "눈",
        WeatherKind.Thunderstorm => "뇌우",
        WeatherKind.Hail => "우박",
        _ => "알 수 없음"
    };

    private static double SanitizeNonNegative(double value) =>
        double.IsFinite(value) && value > 0.0 ? value : 0.0;

    private static double NormalizeAngleDeg(double deg)
    {
        if (!double.IsFinite(deg))
        {
            return 0.0;
        }

        double mod = deg % 360.0;
        return mod < 0.0 ? mod + 360.0 : mod;
    }
}
