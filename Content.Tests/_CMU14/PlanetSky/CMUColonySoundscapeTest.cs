using System;
using System.Linq;
using Content.Client.CMU14.PlanetSky;
using Content.Shared.CMU14.PlanetSky;
using NUnit.Framework;

namespace Content.Tests.CMU14.PlanetSky;

[TestFixture]
public sealed class CMUColonySoundscapeTest
{
    [TestCase("woodland")]
    [TestCase("diver")]
    [TestCase("howler")]
    [TestCase("marsh")]
    [TestCase("crickets")]
    public void WildlifeFollowsCombatRecovery(string name)
    {
        Assert.That(CMUColonySoundscape.Response(name, true, 0, 1), Is.Zero);
        Assert.That(CMUColonySoundscape.Response(name, false, 0.7f, 1), Is.EqualTo(0.7f));
    }

    [Test]
    public void ShedElectricalLoadWithoutSilencingTheWindOrHull()
    {
        foreach (var machine in new[] { "Ship/ducts", "Ship/spool", "engine", "pistons", "borer", "kilns" })
        {
            Assert.That(CMUColonySoundscape.Response(machine, false, 1, 0), Is.Zero);
            Assert.That(CMUColonySoundscape.Response(machine, true, 1, 0), Is.EqualTo(1));
        }

        foreach (var natural in new[] { "Ship/strain", "drips", "rapids", "rockfall" })
            Assert.That(CMUColonySoundscape.Response(natural, false, 0, 0), Is.EqualTo(1));

        Assert.That(CMUColonySoundscape.Response("leaves", false, 0, 1.3f),
            Is.GreaterThan(CMUColonySoundscape.Response("leaves", false, 0, 0)));
    }

    [TestCase("CMUAreaShepSRiver", "rapids")]
    [TestCase("CMUAreaShepEJungle", "leaves")]
    [TestCase("CMUAreaShepHospital", "Ship/coolant")]
    [TestCase("CMUAreaMcneilDeepCaves", "karst")]
    [TestCase("RMCAreaVaraderoExteriorEastbeach", "breakers")]
    [TestCase("RMCAreaPortNereidEngineering", "pistons")]
    [TestCase("AU14AreaStableGarrisonMotorPool", "Ship/bay")]
    [TestCase("RMCAreaDesertDamLandingConsole2", null)]
    [TestCase("RMCAreaDesertDamInteriorDamInteriorEngineRoom", "pistons")]
    [TestCase("RMCAreaDesertDamBuildingWaterTreatmentOne", "spillway")]
    [TestCase("AU14AreaStableGarrisonNorthDesert", "dunes")]
    public void RecognizesZones(string id, string? expected)
        => Assert.That(CMUColonySoundscape.AreaLayer(id), Is.EqualTo(expected));

    [TestCase("RMCHybrisaRainVeryLight", false, "mist", 0.26f)]
    [TestCase("RMCStrataStormLight", true, "tinroof", 0.48f)]
    [TestCase("CMUWeatherAcidRain", true, "tinroof", 1f)]
    [TestCase("WeatherSnowfallMedium", false, "whiteout", 0.72f)]
    [TestCase("CMUWeatherNitrogenCold", false, "whiteout", 1f)]
    [TestCase("WeatherSandstormHeavy", true, "dunes", 1f)]
    [TestCase("CMUCharonsCrucibleAshStormHeavy", false, "cinders", 1f)]
    [TestCase("CMUWeatherMetalDust", false, "cinders", 1f)]
    [TestCase("WeatherHail", false, "sleet", 1f)]
    [TestCase("CMUWeatherSporeCloud", false, "mist", 1f)]
    [TestCase("Clear", false, null, 1f)]
    public void Precipitation(string id, bool covered, string? expected, float severity)
    {
        Assert.That(CMUColonySoundscape.WeatherLayer(id, covered), Is.EqualTo(expected));
        Assert.That(CMUColonySoundscape.Severity(id), Is.EqualTo(severity));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void SmoothDailyCycle(bool sunlight)
    {
        float Weight(int second) => CMUColonySoundscape.DayWeight(
            CMUColonyClock.SolarTime(TimeSpan.FromSeconds(second)), sunlight);
        Assert.That(Weight(180), Is.EqualTo(1));
        Assert.That(Weight(715), Is.Zero);
        Assert.That(Weight(0), Is.EqualTo(Weight(900)));
        Assert.That(Weight(550), Is.EqualTo(sunlight ? 0 : 1));
        for (var i = 1; i <= 900; i++)
            Assert.That(Math.Abs(Weight(i) - Weight(i - 1)), Is.LessThan(0.015f));
    }

    [Test]
    public void EveryVariantHasADistinctMix()
    {
        var mixes = CMUColonySoundscape.Profiles.Values.ToArray();
        Assert.That(mixes.Select(m => (m.Bed, m.Day, m.Night)), Is.Unique);
        Assert.That(mixes.All(m => m.Day != m.Night && m.Detail != m.Alternate), Is.True);
    }
}
