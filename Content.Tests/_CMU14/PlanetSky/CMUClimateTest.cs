using Content.Client.CMU14.PlanetSky;
using Content.Shared.CMU14.PlanetSky;
using NUnit.Framework;

namespace Content.Tests.CMU14.PlanetSky;

[TestFixture]
public sealed class CMUClimateTest
{
    [TestCase("auShivas", true)]
    [TestCase("TartarusPrison", true)]
    [TestCase("Sheperds", false)]
    [TestCase("BosenmoriBasho", false)]
    [TestCase("au14sorokyne", false)]
    [TestCase("StableGarrisonRedux", false)]
    [TestCase("cmufortmcneil", false)]
    [TestCase("aucorsat", false)]
    [TestCase("unknown", false)]
    public void ExplicitSnowClimates(string id, bool snow)
        => Assert.That(CMUClimate.AllowsSnow(id), Is.EqualTo(snow));

    [TestCase("Sheperds", "WeatherSnowfallLight", 0f)]
    [TestCase("BosenmoriBasho", "RMCStrataBlizzard", 0f)]
    [TestCase("au14sorokyne", "CMUWeatherNitrogenCold", 0f)]
    [TestCase("auShivas", "WeatherHail", 0f)]
    [TestCase("auShivas", "RMCStrataStormLight", 0f)]
    [TestCase("auShivas", "WeatherSnowfallLight", .43f)]
    public void OnlyActiveSnowOnSnowPlanets(string map, string weather, float expected)
        => Assert.That(CMUWindSystem.SnowIntensity(map, weather, .43f), Is.EqualTo(expected));

    [TestCase("WeatherSnowfallLight", true)]
    [TestCase("WeatherSnowfallMedium", true)]
    [TestCase("WeatherSnowfallHeavy", true)]
    [TestCase("CMUWeatherNitrogenCold", true)]
    [TestCase("RMCStrataSnowing", true)]
    [TestCase("RMCStrataBlizzard", true)]
    [TestCase("RMCStrataClearsky", true)]
    [TestCase("RMCStrataStormLight", false)]
    [TestCase("WeatherRain", false)]
    [TestCase("RMCBigRedDust", false)]
    [TestCase("WeatherHail", false)]
    public void SnowWeatherIncludesTheInheritedColdEffect(string id, bool snow)
        => Assert.That(CMUClimate.IsSnow(id), Is.EqualTo(snow));
}
