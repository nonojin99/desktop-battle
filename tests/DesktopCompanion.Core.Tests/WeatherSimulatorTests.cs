using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Core.Weather;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class WeatherSimulatorTests
{
    [Fact]
    public void CycleNext_CyclesThroughAllSevenModesAndWrapsBackToLive()
    {
        var sim = new WeatherSimulator();
        Assert.Equal(WeatherSimMode.Live, sim.Mode);

        WeatherSimMode[] expectedOrder =
        {
            WeatherSimMode.Clear,
            WeatherSimMode.Rain,
            WeatherSimMode.HeavyRain,
            WeatherSimMode.Snow,
            WeatherSimMode.Thunderstorm,
            WeatherSimMode.Off,
            WeatherSimMode.Live
        };

        foreach (WeatherSimMode expected in expectedOrder)
        {
            WeatherSimMode actual = sim.CycleNext();
            Assert.Equal(expected, actual);
            Assert.Equal(expected, sim.Mode);
        }
    }

    [Fact]
    public void Resolve_ReturnsLiveStateInLiveModeAndSyntheticStatesInOverrideModes()
    {
        WeatherState live = WmoWeatherMapper.Map(
            wmoCode: 3,
            temperatureC: 19.0,
            precipitationMmH: 0.0,
            windSpeedKmh: 9.0,
            locationLabel: "Busan",
            latitude: 35.1796,
            longitude: 129.0756,
            source: WeatherSource.Live);

        var sim = new WeatherSimulator(WeatherSimMode.Live);
        Assert.Same(live, sim.Resolve(live));

        sim.SetMode(WeatherSimMode.Rain);
        WeatherState rain = sim.Resolve(live);
        Assert.Equal(WeatherKind.Rain, rain.Kind);
        Assert.Equal(WeatherSource.Simulated, rain.Source);
        Assert.Equal("Busan", rain.LocationLabel);
        Assert.InRange(rain.Intensity, 0.4, 0.8);

        sim.SetMode(WeatherSimMode.HeavyRain);
        WeatherState heavyRain = sim.Resolve(live);
        Assert.Equal(WeatherKind.Rain, heavyRain.Kind);
        Assert.True(WmoWeatherMapper.IsHeavyRain(heavyRain));
        Assert.True(heavyRain.Intensity > rain.Intensity);

        sim.SetMode(WeatherSimMode.Snow);
        WeatherState snow = sim.Resolve(live);
        Assert.Equal(WeatherKind.Snow, snow.Kind);
        Assert.True(snow.TemperatureC < 0.0);
        Assert.True(snow.Intensity >= 0.7);

        sim.SetMode(WeatherSimMode.Thunderstorm);
        WeatherState storm = sim.Resolve(live);
        Assert.Equal(WeatherKind.Thunderstorm, storm.Kind);
        Assert.True(WmoWeatherMapper.IsThunderstorm(storm.Kind));

        sim.SetMode(WeatherSimMode.Off);
        WeatherState off = sim.Resolve(live);
        Assert.True(sim.IsOff);
        Assert.Equal(WeatherKind.Clear, off.Kind);
        Assert.Equal(0.0, off.Intensity);
    }

    [Theory]
    [InlineData("live", WeatherSimMode.Live)]
    [InlineData("HeavyRain", WeatherSimMode.HeavyRain)]
    [InlineData("heavy_rain", WeatherSimMode.HeavyRain)]
    [InlineData("THUNDERSTORM", WeatherSimMode.Thunderstorm)]
    [InlineData("snow", WeatherSimMode.Snow)]
    [InlineData("off", WeatherSimMode.Off)]
    [InlineData("unknown_mode", WeatherSimMode.Live)]
    public void ParseMode_HandlesCaseInsensitiveAliasesAndFallback(string raw, WeatherSimMode expected)
    {
        Assert.Equal(expected, WeatherSimulator.ParseMode(raw));
    }
}
