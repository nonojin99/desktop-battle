using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Core.Weather;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class WmoWeatherMapperTests
{
    [Theory]
    [InlineData(0, WeatherKind.Clear)]
    [InlineData(1, WeatherKind.PartlyCloudy)]
    [InlineData(2, WeatherKind.PartlyCloudy)]
    [InlineData(3, WeatherKind.Overcast)]
    [InlineData(45, WeatherKind.Fog)]
    [InlineData(48, WeatherKind.Fog)]
    [InlineData(51, WeatherKind.Drizzle)]
    [InlineData(53, WeatherKind.Drizzle)]
    [InlineData(55, WeatherKind.Drizzle)]
    [InlineData(56, WeatherKind.FreezingRain)]
    [InlineData(57, WeatherKind.FreezingRain)]
    [InlineData(66, WeatherKind.FreezingRain)]
    [InlineData(67, WeatherKind.FreezingRain)]
    [InlineData(61, WeatherKind.Rain)]
    [InlineData(63, WeatherKind.Rain)]
    [InlineData(65, WeatherKind.Rain)]
    [InlineData(80, WeatherKind.Rain)]
    [InlineData(82, WeatherKind.Rain)]
    [InlineData(71, WeatherKind.Snow)]
    [InlineData(73, WeatherKind.Snow)]
    [InlineData(75, WeatherKind.Snow)]
    [InlineData(77, WeatherKind.Snow)]
    [InlineData(85, WeatherKind.Snow)]
    [InlineData(86, WeatherKind.Snow)]
    [InlineData(95, WeatherKind.Thunderstorm)]
    [InlineData(96, WeatherKind.Hail)]
    [InlineData(99, WeatherKind.Hail)]
    [InlineData(-1, WeatherKind.Unknown)]
    [InlineData(42, WeatherKind.Unknown)]
    [InlineData(120, WeatherKind.Unknown)]
    public void MapCode_MapsAllWmoCategoriesAndUnknownFallback(int wmoCode, WeatherKind expected)
    {
        Assert.Equal(expected, WmoWeatherMapper.MapCode(wmoCode));
    }

    [Fact]
    public void Map_ClampsIntensityAndSanitizesOutOfBoundsInputs()
    {
        WeatherState extremeRain = WmoWeatherMapper.Map(
            wmoCode: 65,
            temperatureC: 18.5,
            precipitationMmH: 500.0,
            windSpeedKmh: -12.0,
            isDay: false,
            cloudCoverPct: 180.0,
            windDirectionDeg: -45.0,
            locationLabel: "  Seoul  ",
            latitude: 999.0,
            longitude: -999.0);

        Assert.Equal(WeatherKind.Rain, extremeRain.Kind);
        Assert.InRange(extremeRain.Intensity, 0.0, 1.0);
        Assert.Equal(1.0, extremeRain.Intensity, precision: 6);
        Assert.True(WmoWeatherMapper.IsHeavyRain(extremeRain));
        Assert.Equal(0.0, extremeRain.WindSpeedKmh);
        Assert.Equal(100.0, extremeRain.CloudCoverPct);
        Assert.Equal(315.0, extremeRain.WindDirectionDeg, precision: 4);
        Assert.Equal("Seoul", extremeRain.LocationLabel);
        Assert.Equal(90.0, extremeRain.Latitude);
        Assert.Equal(-180.0, extremeRain.Longitude);
        Assert.False(extremeRain.IsDay);
    }

    [Fact]
    public void Map_HandlesNaNAndLightVsHeavySnowIntensity()
    {
        WeatherState lightSnow = WmoWeatherMapper.Map(
            wmoCode: 71,
            temperatureC: -2.0,
            precipitationMmH: 0.4,
            windSpeedKmh: double.NaN,
            snowfallCmH: 0.5);

        WeatherState heavySnow = WmoWeatherMapper.Map(
            wmoCode: 75,
            temperatureC: -6.0,
            precipitationMmH: 3.0,
            windSpeedKmh: 25.0,
            snowfallCmH: 4.0);

        Assert.Equal(WeatherKind.Snow, lightSnow.Kind);
        Assert.Equal(0.0, lightSnow.WindSpeedKmh);
        Assert.True(heavySnow.Intensity > lightSnow.Intensity);
        Assert.Equal(1.0, heavySnow.Intensity, precision: 6);
    }

    [Fact]
    public void OpenMeteoParser_ParsesValidForecastAndGeocodingFixtures()
    {
        const string forecastJson = """
        {
          "latitude": 37.5665,
          "longitude": 126.978,
          "current": {
            "time": "2026-12-18T12:00",
            "temperature_2m": -1.5,
            "precipitation": 1.8,
            "rain": 0.0,
            "showers": 0.0,
            "snowfall": 2.0,
            "weather_code": 73,
            "cloud_cover": 92,
            "wind_speed_10m": 16.4,
            "wind_direction_10m": 310,
            "is_day": 1
          }
        }
        """;

        DateTimeOffset fetched = new(2026, 12, 18, 12, 5, 0, TimeSpan.Zero);
        bool ok = OpenMeteoParser.TryParseCurrentWeather(
            forecastJson,
            "Seoul",
            37.5665,
            126.9780,
            fetched,
            WeatherSource.Live,
            out WeatherState? state);

        Assert.True(ok);
        Assert.NotNull(state);
        Assert.Equal(WeatherKind.Snow, state!.Kind);
        Assert.Equal(73, state.WmoCode);
        Assert.Equal(-1.5, state.TemperatureC, precision: 3);
        Assert.Equal(2.0, state.SnowfallCmH, precision: 3);
        Assert.Equal(0.8, state.Intensity, precision: 3);
        Assert.True(state.IsDay);
        Assert.False(state.IsStale);

        const string geocodeJson = """
        {
          "results": [
            { "name": "Seoul", "admin1": "Seoul", "country": "South Korea", "latitude": 37.566, "longitude": 126.9784 },
            { "name": "Busan", "admin1": "Busan", "country": "South Korea", "latitude": 35.1028, "longitude": 129.0403 }
          ]
        }
        """;

        IReadOnlyList<GeocodingCandidate> candidates = OpenMeteoParser.ParseGeocodingResults(geocodeJson);
        Assert.Equal(2, candidates.Count);
        Assert.Equal("Seoul", candidates[0].Name);
        Assert.Equal("Busan", candidates[1].Name);
        Assert.False(OpenMeteoParser.TryParseCurrentWeather("{bad json", "Seoul", 0, 0, fetched, WeatherSource.Live, out _));
        Assert.Empty(OpenMeteoParser.ParseGeocodingResults("{bad json"));
    }
}
