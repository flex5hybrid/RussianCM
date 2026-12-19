using System.Collections.Generic;
using Content.Client.CMU14.PlanetSky;
using Content.IntegrationTests.Fixtures;
using Content.Server.Weather;
using Content.Shared._RMC14.Areas;
using Content.Shared._RMC14.Rules;
using Content.Shared.CMU14.PlanetSky;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.PlanetSky;

[TestFixture]
public sealed class CMUColonySoundscapeTest : GameTest
{
    [Test]
    public async Task ProfilesCoverLoadedPlanetMaps()
    {
        await Server.WaitAssertion(() =>
        {
            var maps = new HashSet<string>();
            foreach (var proto in Server.ProtoMan.EnumeratePrototypes<EntityPrototype>())
            {
                if (proto.Abstract || !proto.TryComp(out RMCPlanetMapPrototypeComponent? planet, SEntMan.ComponentFactory))
                    continue;

                // Dropship and recruit test fixtures register the carrier as a dummy planet.
                if (planet.MapId != "USSBushRedux")
                    maps.Add(planet.MapId);
            }

            Assert.That(CMUColonySoundscape.Profiles.Keys, Is.EquivalentTo(maps));
        });
    }

    [Test]
    public async Task ClientFollowsRainIntoHospitalAndUnderground()
    {
        var map = await Pair.CreateTestMap();
        var session = ServerSession!;
        var previous = session.AttachedEntity;
        try
        {
            await Server.WaitAssertion(() =>
            {
                var ambience = SEntMan.EnsureComponent<CMUMapAmbienceComponent>(map.MapUid);
                ambience.ColonyMapId = "Sheperds";
                ambience.DayCycle = true;
                SEntMan.Dirty(map.MapUid, ambience);
                SetArea("CMUAreaShepSRiver");
                var listener = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
                Server.PlayerMan.SetAttachedEntity(session, listener);
                Assert.That(Server.System<WeatherSystem>().TryAddWeather(map.MapUid, "WeatherRain", out _), Is.True);
            });
            await Check("leaves", "rapids", "mist");

            await Server.WaitAssertion(() => SetArea("CMUAreaShepHospital"));
            await Check("leaves", "Ship/coolant", "tinroof");

            await Server.WaitAssertion(() => SetArea("CMUAreaMcneilDeepCaves"));
            await Check("leaves", "karst", null);

            await Server.WaitAssertion(() =>
            {
                SetArea("CMUAreaShepSRiver");
                SEntMan.EnsureComponent<Content.Shared.CMU14.Audio.CMUCabinAcousticsComponent>(map.MapUid);
            });
            await Check("leaves", null, null);
            await Server.WaitAssertion(() => SEntMan.RemoveComponent<CMUMapAmbienceComponent>(map.MapUid));
            await Check(null, null, null);
        }
        finally
        {
            await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(session, previous));
        }

        void SetArea(string id)
        {
            var areas = SEntMan.EnsureComponent<AreaGridComponent>(map.Grid.Owner);
            Server.System<AreaSystem>().ReplaceArea(areas, Vector2i.Zero, id);
            SEntMan.Dirty(map.Grid.Owner, areas);
        }

        async Task Check(string? bed, string? area, string? weather)
        {
            await Pair.RunUntilSynced();
            await Pair.RunTicksSync(23);
            await Client.WaitAssertion(() =>
            {
                var mix = Client.System<CMUMapAmbienceSystem>();
                Assert.That(mix.Bed, Is.EqualTo(bed));
                Assert.That(mix.LocalLayer, Is.EqualTo(area));
                Assert.That(mix.WeatherLayer, Is.EqualTo(weather));
                if (bed != null && area != "rapids")
                {
                    Assert.That(mix.Isolated, Is.EqualTo(weather == null));
                    foreach (var name in new[] { "wind", "woodland", "crickets", "leaves", "weather/WeatherRain" })
                        Assert.That(mix.TargetOf(name), Is.Zero, name);
                }
            });
        }
    }
}
