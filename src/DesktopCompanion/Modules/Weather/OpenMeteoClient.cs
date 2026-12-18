using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Core.Weather;
using DesktopCompanion.Shell;

namespace DesktopCompanion.Modules.Weather;

/// <summary>
/// Keyless Open-Meteo current-weather and geocoding HTTP client with disk cache fallback
/// and exponential backoff on offline/transient failures. Never blocks the UI thread and
/// never throws unhandled exceptions.
/// </summary>
internal sealed class OpenMeteoClient
{
    private const string ForecastBaseUrl = "https://api.open-meteo.com/v1/forecast";
    private const string GeocodingBaseUrl = "https://geocoding-api.open-meteo.com/v1/search";
    private const int MaxBackoffMinutes = 30;

    private static readonly HttpClient SharedHttpClient = CreateSharedClient();

    private readonly string _cachePath;
    private readonly object _stateLock = new();

    private WeatherState? _lastKnown;
    private int _consecutiveFailures;
    private DateTimeOffset _nextRetryAllowedUtc = DateTimeOffset.MinValue;

    public WeatherState? LastKnown
    {
        get
        {
            lock (_stateLock)
            {
                return _lastKnown;
            }
        }
    }

    public int ConsecutiveFailures
    {
        get
        {
            lock (_stateLock)
            {
                return _consecutiveFailures;
            }
        }
    }

    public TimeSpan CurrentBackoffDelay
    {
        get
        {
            lock (_stateLock)
            {
                if (_consecutiveFailures <= 0)
                {
                    return TimeSpan.Zero;
                }

                int minutes = Math.Min(MaxBackoffMinutes, 1 << Math.Min(5, _consecutiveFailures - 1));
                return TimeSpan.FromMinutes(minutes);
            }
        }
    }

    public OpenMeteoClient(string? cachePath = null)
    {
        _cachePath = string.IsNullOrWhiteSpace(cachePath)
            ? Path.Combine(Log.LocalDataDir, "weather_cache.json")
            : cachePath;
    }

    /// <summary>
    /// Attempts to load a previously cached weather reading from local app data for offline startup.
    /// </summary>
    public WeatherState? TryLoadCachedWeather(string fallbackCityName, double fallbackLat, double fallbackLon)
    {
        try
        {
            if (!File.Exists(_cachePath))
            {
                return null;
            }

            string raw = File.ReadAllText(_cachePath);
            using JsonDocument doc = JsonDocument.Parse(raw);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            string city = root.TryGetProperty("cityName", out JsonElement cityEl) && cityEl.ValueKind == JsonValueKind.String
                ? cityEl.GetString() ?? fallbackCityName
                : fallbackCityName;
            double lat = root.TryGetProperty("latitude", out JsonElement latEl) && latEl.TryGetDouble(out double parsedLat)
                ? parsedLat
                : fallbackLat;
            double lon = root.TryGetProperty("longitude", out JsonElement lonEl) && lonEl.TryGetDouble(out double parsedLon)
                ? parsedLon
                : fallbackLon;
            DateTimeOffset fetchedAt = root.TryGetProperty("fetchedAtUtc", out JsonElement fetchedEl) &&
                                       fetchedEl.ValueKind == JsonValueKind.String &&
                                       DateTimeOffset.TryParse(fetchedEl.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset ts)
                ? ts
                : DateTimeOffset.UtcNow;

            string? payload = root.TryGetProperty("payload", out JsonElement payloadEl) && payloadEl.ValueKind == JsonValueKind.String
                ? payloadEl.GetString()
                : null;

            if (OpenMeteoParser.TryParseCurrentWeather(
                    payload,
                    city,
                    lat,
                    lon,
                    fetchedAt,
                    WeatherSource.Cached,
                    out WeatherState? state) && state is not null)
            {
                lock (_stateLock)
                {
                    _lastKnown = state;
                }

                return state;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"OpenMeteoClient cache load failed: {ex.Message}");
        }

        return null;
    }

    /// <summary>
    /// Fetches current weather from Open-Meteo without an API key.
    /// Falls back gracefully to the last known <see cref="WeatherState"/> (or cached state) on failure.
    /// </summary>
    public async Task<WeatherState?> FetchCurrentWeatherAsync(
        double lat,
        double lon,
        string cityName,
        CancellationToken cancellationToken = default,
        bool bypassBackoff = false)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (!bypassBackoff)
        {
            lock (_stateLock)
            {
                if (now < _nextRetryAllowedUtc)
                {
                    return _lastKnown;
                }
            }
        }

        string safeCity = string.IsNullOrWhiteSpace(cityName) ? "Seoul" : cityName.Trim();
        string latStr = Math.Clamp(lat, -90.0, 90.0).ToString("F4", CultureInfo.InvariantCulture);
        string lonStr = Math.Clamp(lon, -180.0, 180.0).ToString("F4", CultureInfo.InvariantCulture);

        string url =
            $"{ForecastBaseUrl}?latitude={latStr}&longitude={lonStr}" +
            "&current=temperature_2m,relative_humidity_2m,weather_code,wind_speed_10m,wind_direction_10m,precipitation,snowfall,cloud_cover,is_day" +
            "&timezone=auto";

        try
        {
            using HttpResponseMessage response = await SharedHttpClient
                .GetAsync(url, HttpCompletionOption.ResponseContentRead, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                RecordFailure(now, $"HTTP {(int)response.StatusCode}");
                return LastKnown;
            }

            string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            DateTimeOffset fetchedAt = DateTimeOffset.UtcNow;

            if (OpenMeteoParser.TryParseCurrentWeather(
                    json,
                    safeCity,
                    lat,
                    lon,
                    fetchedAt,
                    WeatherSource.Live,
                    out WeatherState? parsed) && parsed is not null)
            {
                lock (_stateLock)
                {
                    _lastKnown = parsed;
                    _consecutiveFailures = 0;
                    _nextRetryAllowedUtc = DateTimeOffset.MinValue;
                }

                TrySaveCache(safeCity, lat, lon, fetchedAt, json);
                return parsed;
            }

            RecordFailure(now, "Invalid JSON payload");
            return LastKnown;
        }
        catch (OperationCanceledException)
        {
            return LastKnown;
        }
        catch (Exception ex)
        {
            RecordFailure(now, ex.Message);
            return LastKnown;
        }
    }

    /// <summary>
    /// Searches cities via Open-Meteo Geocoding API without an API key.
    /// Never throws unhandled exceptions; returns an empty list on error or cancellation.
    /// </summary>
    public async Task<IReadOnlyList<GeocodingCandidate>> SearchCityAsync(
        string query,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return Array.Empty<GeocodingCandidate>();
        }

        string trimmed = query.Trim();
        string url =
            $"{GeocodingBaseUrl}?name={Uri.EscapeDataString(trimmed)}&count=5&language=ko&format=json";

        try
        {
            using HttpResponseMessage response = await SharedHttpClient
                .GetAsync(url, HttpCompletionOption.ResponseContentRead, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                Log.Warn($"OpenMeteo geocoding HTTP {(int)response.StatusCode} for '{trimmed}'.");
                return Array.Empty<GeocodingCandidate>();
            }

            string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return OpenMeteoParser.ParseGeocodingResults(json);
        }
        catch (OperationCanceledException)
        {
            return Array.Empty<GeocodingCandidate>();
        }
        catch (Exception ex)
        {
            Log.Warn($"OpenMeteo geocoding failed for '{trimmed}': {ex.Message}");
            return Array.Empty<GeocodingCandidate>();
        }
    }

    public void ResetBackoff()
    {
        lock (_stateLock)
        {
            _consecutiveFailures = 0;
            _nextRetryAllowedUtc = DateTimeOffset.MinValue;
        }
    }

    private void RecordFailure(DateTimeOffset nowUtc, string reason)
    {
        TimeSpan delay;
        lock (_stateLock)
        {
            _consecutiveFailures = Math.Min(10, _consecutiveFailures + 1);
            int backoffMinutes = Math.Min(MaxBackoffMinutes, 1 << Math.Min(5, _consecutiveFailures - 1));
            delay = TimeSpan.FromMinutes(backoffMinutes);
            _nextRetryAllowedUtc = nowUtc + delay;
        }

        Log.Warn($"OpenMeteo forecast fetch failed ({reason}); backing off for {delay.TotalMinutes:0} min.");
    }

    private void TrySaveCache(string cityName, double lat, double lon, DateTimeOffset fetchedAtUtc, string payload)
    {
        try
        {
            string? dir = Path.GetDirectoryName(_cachePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var envelope = new
            {
                cityName,
                latitude = lat,
                longitude = lon,
                fetchedAtUtc = fetchedAtUtc.ToString("O", CultureInfo.InvariantCulture),
                payload
            };

            string tempPath = _cachePath + ".tmp";
            File.WriteAllText(tempPath, JsonSerializer.Serialize(envelope));
            File.Move(tempPath, _cachePath, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Warn($"OpenMeteo cache write failed: {ex.Message}");
        }
    }

    private static HttpClient CreateSharedClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(8)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DesktopCompanion/2.0");
        return client;
    }
}
