using System.Globalization;
using System.Text.Json;
using DesktopCompanion.Core.Contracts;

namespace DesktopCompanion.Core.Weather;

/// <summary>
/// City location candidate returned by the Open-Meteo Geocoding API.
/// </summary>
public sealed record GeocodingCandidate(
    string Name,
    string? Admin1,
    string? Country,
    double Latitude,
    double Longitude)
{
    public string DisplayName
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Admin1) && !string.IsNullOrWhiteSpace(Country))
            {
                return $"{Name}, {Admin1}, {Country}";
            }

            if (!string.IsNullOrWhiteSpace(Country))
            {
                return $"{Name}, {Country}";
            }

            return Name;
        }
    }
}

/// <summary>
/// Pure .NET JSON parsers for Open-Meteo forecast and geocoding payloads.
/// </summary>
public static class OpenMeteoParser
{
    public static readonly TimeSpan StaleThreshold = TimeSpan.FromMinutes(45);

    /// <summary>
    /// Parses an Open-Meteo <c>/v1/forecast?...&amp;current=...</c> JSON payload into a <see cref="WeatherState"/>.
    /// </summary>
    public static bool TryParseCurrentWeather(
        string? json,
        string locationLabel,
        double fallbackLatitude,
        double fallbackLongitude,
        DateTimeOffset fetchedAtUtc,
        WeatherSource source,
        out WeatherState? state)
    {
        state = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            if (!root.TryGetProperty("current", out JsonElement current) ||
                current.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            int wmoCode = TryGetInt(current, "weather_code", out int parsedCode) ? parsedCode : 0;
            double tempC = TryGetDouble(current, "temperature_2m", out double parsedTemp) ? parsedTemp : 20.0;
            double precip = TryGetDouble(current, "precipitation", out double parsedPrecip) ? parsedPrecip : 0.0;
            double rain = TryGetDouble(current, "rain", out double parsedRain) ? parsedRain : 0.0;
            double showers = TryGetDouble(current, "showers", out double parsedShowers) ? parsedShowers : 0.0;
            double effectivePrecip = Math.Max(precip, rain + showers);
            double snowfall = TryGetDouble(current, "snowfall", out double parsedSnow) ? parsedSnow : 0.0;
            double cloud = TryGetDouble(current, "cloud_cover", out double parsedCloud) ? parsedCloud : 0.0;
            double windSpeed = TryGetDouble(current, "wind_speed_10m", out double parsedWind) ? parsedWind : 0.0;
            double windDir = TryGetDouble(current, "wind_direction_10m", out double parsedWindDir) ? parsedWindDir : 0.0;
            bool isDay = !TryGetInt(current, "is_day", out int isDayInt) || isDayInt != 0;

            double lat = TryGetDouble(root, "latitude", out double parsedLat) ? parsedLat : fallbackLatitude;
            double lon = TryGetDouble(root, "longitude", out double parsedLon) ? parsedLon : fallbackLongitude;

            DateTimeOffset observedAt = fetchedAtUtc;
            if (current.TryGetProperty("time", out JsonElement timeEl) &&
                timeEl.ValueKind == JsonValueKind.String &&
                DateTimeOffset.TryParse(
                    timeEl.GetString(),
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal,
                    out DateTimeOffset parsedTime))
            {
                observedAt = parsedTime;
            }

            bool isStale = source == WeatherSource.Cached &&
                           (DateTimeOffset.UtcNow - fetchedAtUtc) > StaleThreshold;

            state = WmoWeatherMapper.Map(
                wmoCode: wmoCode,
                temperatureC: tempC,
                precipitationMmH: effectivePrecip,
                windSpeedKmh: windSpeed,
                isDay: isDay,
                snowfallCmH: snowfall,
                cloudCoverPct: cloud,
                windDirectionDeg: windDir,
                locationLabel: locationLabel,
                latitude: lat,
                longitude: lon,
                observedAt: observedAt,
                fetchedAt: fetchedAtUtc,
                source: source,
                isStale: isStale);

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Parses an Open-Meteo <c>/v1/search</c> geocoding JSON payload into candidate locations.
    /// </summary>
    public static IReadOnlyList<GeocodingCandidate> ParseGeocodingResults(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Array.Empty<GeocodingCandidate>();
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("results", out JsonElement results) ||
                results.ValueKind != JsonValueKind.Array)
            {
                return Array.Empty<GeocodingCandidate>();
            }

            var list = new List<GeocodingCandidate>();
            foreach (JsonElement item in results.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                string? name = TryGetString(item, "name");
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                if (!TryGetDouble(item, "latitude", out double lat) ||
                    !TryGetDouble(item, "longitude", out double lon))
                {
                    continue;
                }

                string? admin1 = TryGetString(item, "admin1");
                string? country = TryGetString(item, "country");

                list.Add(new GeocodingCandidate(name.Trim(), admin1, country, lat, lon));
            }

            return list;
        }
        catch (JsonException)
        {
            return Array.Empty<GeocodingCandidate>();
        }
    }

    private static bool TryGetDouble(JsonElement obj, string name, out double value)
    {
        if (obj.TryGetProperty(name, out JsonElement el) &&
            el.ValueKind == JsonValueKind.Number &&
            el.TryGetDouble(out value) &&
            double.IsFinite(value))
        {
            return true;
        }

        value = 0.0;
        return false;
    }

    private static bool TryGetInt(JsonElement obj, string name, out int value)
    {
        if (obj.TryGetProperty(name, out JsonElement el) &&
            el.ValueKind == JsonValueKind.Number &&
            el.TryGetInt32(out value))
        {
            return true;
        }

        value = 0;
        return false;
    }

    private static string? TryGetString(JsonElement obj, string name)
    {
        if (obj.TryGetProperty(name, out JsonElement el) && el.ValueKind == JsonValueKind.String)
        {
            return el.GetString();
        }

        return null;
    }
}
