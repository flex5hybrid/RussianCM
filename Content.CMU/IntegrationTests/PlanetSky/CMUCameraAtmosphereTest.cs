using Content.Client.CMU14.Audio;
using Content.Client.CMU14.PlanetSky;
using Content.Client.Light;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Vehicle;
using Content.Shared._RMC14.Vehicle.Viewport;
using Content.Shared.CMU14.PlanetSky;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.PlanetSky;

[TestFixture]
public sealed class CMUCameraAtmosphereTest : GameTest
{
    [Test]
    public async Task TankCameraKeepsExteriorSkyAndInteriorAcoustics()
    {
        var map = await Pair.CreateTestMap();
        var session = ServerSession!;
        var previous = session.AttachedEntity;
        EntityUid tank = default;
        EntityUid listener = default;
        try
        {
            await Server.WaitAssertion(() =>
            {
                var sky = SEntMan.EnsureComponent<CMUMapAmbienceComponent>(map.MapUid);
                sky.ColonyMapId = "StableGarrisonRedux";
                sky.DayCycle = true;
                SEntMan.Dirty(map.MapUid, sky);
                tank = SEntMan.SpawnEntity("VehicleTank", map.GridCoords);
                Assert.That(Server.System<VehicleSystem>().TryGetInteriorEntryCoordinates(tank, 0, out var entry), Is.True);
                listener = SEntMan.SpawnEntity("CMMobHuman", entry);
                Server.PlayerMan.SetAttachedEntity(session, listener);
                var view = SEntMan.EnsureComponent<VehicleViewportUserComponent>(listener);
                view.Source = tank;
                SEntMan.Dirty(listener, view);
            });

            foreach (var outside in new[] { true, false, true })
            {
                await Server.WaitAssertion(() => Server.System<SharedEyeSystem>().SetTarget(listener, outside ? tank : null));
                await Pair.RunUntilSynced();
                await Pair.RunTicksSync(14);
                await Client.WaitAssertion(() =>
                {
                    var body = ToClientUid(listener);
                    var cabin = CEntMan.GetComponent<TransformComponent>(body).MapUid;
                    Assert.That(Client.System<CMUCabinAudioSystem>().ActiveCabin, Is.EqualTo(cabin));
                    Assert.That(Client.System<CMUMapAmbienceSystem>().TargetOf("wind"), Is.Zero);
                    var eye = CEntMan.GetComponent<EyeComponent>(body);
                    if (!outside)
                    {
                        Assert.That(eye.Target, Is.Null);
                        return;
                    }

                    Assert.That(eye.Target, Is.EqualTo(ToClientUid(tank)));
                    var world = CEntMan.GetComponent<TransformComponent>(eye.Target!.Value).MapUid!.Value;
                    Assert.That(world, Is.Not.EqualTo(cabin));
                    var view = CEntMan.GetComponent<VehicleViewportUserComponent>(body);
                    Assert.That(RoofOverlay.IsInteriorPeek(view.PeekTarget, eye.Target.Value, view.PreviousTarget), Is.False);
                    var sky = Client.System<CMUWindSystem>().Sample(world);
                    Assert.That(sky.Outdoor, Is.True);
                    Assert.That(sky.Sand, Is.Zero);
                });
            }
        }
        finally
        {
            await Server.WaitPost(() =>
            {
                Server.PlayerMan.SetAttachedEntity(session, previous);
                if (SEntMan.EntityExists(listener))
                    SEntMan.DeleteEntity(listener);
                if (SEntMan.EntityExists(tank))
                    SEntMan.DeleteEntity(tank);
            });
        }
    }
}
