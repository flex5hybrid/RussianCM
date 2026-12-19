using Content.Client.Overlays;
using Content.Shared.CMU14.PlanetSky;
using NUnit.Framework;

namespace Content.Tests.CMU14.PlanetSky;

[TestFixture]
public sealed class CMUPrecipitationTest
{
    [TestCase("RMCHybrisaRainVeryLight", "Rain")]
    [TestCase("RMCStrataStorm", "Rain")]
    [TestCase("WeatherStorm", "Rain")]
    [TestCase("CMUWeatherAcidRain", "Acid")]
    [TestCase("WeatherHail", "Ice")]
    [TestCase("WeatherSnowfallLight", "Snow")]
    [TestCase("RMCStrataBlizzard", "Snow")]
    [TestCase("CMUWeatherNitrogenCold", "Snow")]
    [TestCase("WeatherSandstormHeavy", "Sand")]
    [TestCase("CMUCharonsCrucibleAshStormHeavy", "Ash")]
    [TestCase("CMUWeatherMoltenAshfall", "Cinder")]
    [TestCase("CMUWeatherSporeCloud", "Spore")]
    [TestCase("CMUWeatherMetalDust", "Grit")]
    [TestCase("WeatherFallout", "Fallout")]
    [TestCase("UnrelatedWeather", "Unknown")]
    public void ClimateAndVisualsAgree(string id, string shape)
    {
        var kind = StencilOverlay.Phenomenon(id);
        Assert.That(kind.ToString(), Is.EqualTo(shape));
        Assert.That(kind == StencilOverlay.Fall.Snow, Is.EqualTo(CMUClimate.IsSnow(id)));
    }

    [TestCase("RMCHybrisaRainVeryLight", "RMCHybrisaRainLight", "RMCHybrisaRain")]
    [TestCase("RMCStrataClearsky", "RMCStrataSnowing", "RMCStrataBlizzard")]
    [TestCase("WeatherSnowfallLight", "WeatherSnowfallMedium", "WeatherSnowfallHeavy")]
    [TestCase("WeatherAshfallLight", "WeatherAshfall", "WeatherAshfallHeavy")]
    public void WeatherStagesHaveDistinctDensities(string light, string medium, string heavy)
    {
        var a = StencilOverlay.Intensity(light);
        var b = StencilOverlay.Intensity(medium);
        var c = StencilOverlay.Intensity(heavy);
        Assert.That(a, Is.GreaterThan(0f).And.LessThan(b));
        Assert.That(c, Is.GreaterThan(b).And.LessThanOrEqualTo(1f));
    }
}
