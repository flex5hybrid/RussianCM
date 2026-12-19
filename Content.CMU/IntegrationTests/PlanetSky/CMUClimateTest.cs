using Content.IntegrationTests.Fixtures;
using Content.Server.Weather;
using Content.Shared._RMC14.Weather;
using Content.Shared.CMU14.PlanetSky;
using Content.Shared.StatusEffectNew.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.PlanetSky;

[TestFixture]
public sealed class CMUClimateTest : GameTest
{
    [Test]
    public async Task WarmMapKeepsItsRainAndNeverAccumulatesSnow()
    {
        await OverrideCVar(Side.Server, WinterCVars.Enabled, true);
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var weather = Server.System<WeatherSystem>();
            var cycle = SEntMan.EnsureComponent<RMCWeatherCycleComponent>(map.MapUid);
            Assert.That(cycle.WeatherEvents, Is.Empty);
            Assert.That(weather.TryAddWeather(map.MapUid, "WeatherRain", out var rain), Is.True);
            Assert.That(weather.TrySetWeather(map.MapId, "WeatherSnowfallMedium", out _), Is.False);
            Assert.That(weather.TryAddWeather(map.MapUid, "CMUWeatherNitrogenCold", out _), Is.False);
            Assert.That(weather.TryAddWeather(map.MapId, "RMCStrataBlizzard", out _), Is.False);
            Assert.That(SEntMan.GetComponent<StatusEffectComponent>(rain!.Value).EndEffectTime, Is.Null,
                "Rejected snow must not even start fading existing rain.");
        });

        await RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<WinterSnowComponent>(map.MapUid), Is.False);
            SEntMan.EnsureComponent<CMUSnowClimateComponent>(map.MapUid);
            Assert.That(Server.System<WeatherSystem>().TrySetWeather(map.MapId, "WeatherSnowfallLight", out _), Is.True);
        });

        await RunSeconds(2);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.HasComponent<WinterSnowComponent>(map.MapUid), Is.True));
    }
}
