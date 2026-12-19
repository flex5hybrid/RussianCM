using System.Numerics;
using Content.Client.CMU14.PlanetSky;
using Content.IntegrationTests.Fixtures;
using Content.Server.Weather;
using Content.Shared._RMC14.Areas;
using Content.Shared.CMU14.PlanetSky;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.CMU14.PlanetSky;

[TestFixture]
public sealed class CMUWindTest : GameTest
{
    [Test]
    public async Task WeatherFlowsOutdoorsAndStopsUnderCover()
    {
        var map = await Pair.CreateTestMap();
        var session = ServerSession!;
        var previous = session.AttachedEntity;
        try
        {
            await Server.WaitAssertion(() =>
            {
                SetSky("Sheperds", "CMUAreaShepSRiver");
                var player = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
                Server.PlayerMan.SetAttachedEntity(session, player);
                Assert.That(Server.System<WeatherSystem>().TryAddWeather(map.MapUid, "WeatherRain", out _), Is.True);
            });
            await Check(open: true);
            await Server.WaitAssertion(() => SetSky("Sheperds", "CMUAreaShepHospital"));
            await Check(open: false);
            await Server.WaitAssertion(() => SetSky("CMUCharonsCrucible", "CMUAreaShepSRiver"));
            await Check(open: true, ash: true);
            await Server.WaitAssertion(() => SetSky("aucorsat", "CMUAreaShepSRiver"));
            await Check(open: false, sealedStation: true);
        }
        finally
        {
            await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(session, previous));
        }

        void SetSky(string colony, string area)
        {
            var ambience = SEntMan.EnsureComponent<CMUMapAmbienceComponent>(map.MapUid);
            ambience.ColonyMapId = colony;
            ambience.DayCycle = colony == "Sheperds";
            SEntMan.Dirty(map.MapUid, ambience);
            var areas = SEntMan.EnsureComponent<AreaGridComponent>(map.Grid.Owner);
            Server.System<AreaSystem>().ReplaceArea(areas, Vector2i.Zero, area);
            SEntMan.Dirty(map.Grid.Owner, areas);
        }

        async Task Check(bool open, bool ash = false, bool sealedStation = false)
        {
            await Pair.RunUntilSynced();
            await Pair.RunTicksSync(10);
            await Client.WaitAssertion(() =>
            {
                var wind = Client.System<CMUWindSystem>();
                var point = new MapCoordinates(.5f, .5f, map.MapId);
                var sky = wind.Sample(Client.System<SharedMapSystem>().GetMapOrInvalid(map.MapId));
                Assert.That(sky.Outdoor, Is.EqualTo(!sealedStation));
                Assert.That(sky.Ash > 0, Is.EqualTo(ash));
                Assert.That(sky.Rain > 0, Is.EqualTo(!sealedStation));
                Assert.That(wind.Velocity(point) != Vector2.Zero, Is.EqualTo(open));
                Assert.That(wind.Velocity(MapCoordinates.Nullspace), Is.EqualTo(Vector2.Zero));
            });
        }
    }
}
