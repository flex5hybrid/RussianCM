using Content.Client._RMC14.TacticalMap;
using Content.Client.CMU14.TacticalMap.Reconstruction;
using Content.Shared._RMC14.Areas;
using Content.Shared._RMC14.TacticalMap;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.CCVar;
using Content.Shared.CMU14.Vehicle.Open;
using Content.Shared.Vehicle;
using Robust.Client.UserInterface;
using Robust.Shared.Configuration;

namespace Content.IntegrationTests.CMU14.TacticalMap;

public sealed partial class CMUReconstructionTest
{
    [Test]
    public async Task OpenVehicleLocatorIsPrivateToTheDriverAndPassenger()
    {
        EntityUid jeep = default;
        var riders = new List<EntityUid>();
        await Server.WaitPost(() =>
        {
            var coords = new EntityCoordinates(_upper, new Vector2(4.5f));
            jeep = SEntMan.SpawnEntity("CMUVehicleJeepGunner", coords);
            var seats = SComp<CMUVehicleSeatsComponent>(jeep).SeatEntities;
            var driver = seats.First(uid => SComp<CMUVehicleSeatComponent>(uid).Driver);
            var passenger = seats.First(uid => !SComp<CMUVehicleSeatComponent>(uid).Driver);
            foreach (var seat in new[] { driver, passenger })
            {
                var rider = SEntMan.SpawnEntity("CMMobHuman", SComp<TransformComponent>(seat).Coordinates);
                riders.Add(rider);
                Server.System<CMUVehicleSeatSystem>().ClickSeat(seat, rider);
            }
            Server.System<SharedTransformSystem>().SetCoordinates(_actor, coords);
        });
        await Pair.RunSeconds(4);
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<Content.Server._RMC14.TacticalMap.TacticalMapSystem>();
            foreach (var rider in riders)
                Assert.That(maps.GetMapPositionSource(rider), Is.EqualTo(jeep));
            Assert.That(maps.GetMapPositionSource(_actor), Is.EqualTo(_actor));
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task PassengerMapFollowsHullUntilExit(bool classic)
    {
        var config = Client.ResolveDependency<IConfigurationManager>();
        var previous = config.GetCVar(CCVars.CMUTacMapClassic);
        var session = ServerSession!;
        var original = session.AttachedEntity;
        EntityUid tank = default;
        try
        {
            await Client.WaitPost(() => config.SetCVar(CCVars.CMUTacMapClassic, classic));
            await Server.WaitAssertion(() =>
            {
                _ui.CloseUi(_console, Key, _actor);
                SEntMan.EnsureComponent<AreaGridComponent>(_upper);
                SEntMan.EnsureComponent<TacticalMapComponent>(_upper);
                tank = SEntMan.SpawnEntity("VehicleTank", new EntityCoordinates(_upper, new Vector2(-3.5f, 2.5f)));
                Assert.That(Server.System<VehicleSystem>().TryGetInteriorEntryCoordinates(tank, 0, out var entry), Is.True);
                Server.System<SharedTransformSystem>().SetCoordinates(_actor, entry);
                if (!SEntMan.HasComponent<TacticalMapUserComponent>(_actor))
                    Server.System<Content.Server._RMC14.TacticalMap.TacticalMapSystem>().GrantColonyMap(_actor);
                Server.PlayerMan.SetAttachedEntity(session, _actor);
            });
            await Pair.RunUntilSynced();
            await Server.WaitPost(() => SEntMan.EventBus.RaiseLocalEvent(_actor, new OpenTacticalMapActionEvent { Performer = _actor }));
            await Pair.RunTicksSync(50);

            async Task CheckMarker(Vector2i? tile)
            {
                await Client.WaitAssertion(() =>
                {
                    var windows = Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children;
                    if (classic)
                    {
                        Assert.That(windows.OfType<TacticalMapWindow>().Single().Wrapper.Map.CrewTile, Is.EqualTo(tile));
                        return;
                    }

                    var view = windows.OfType<CMUReconstructionWindow>().Single().SurveyView;
                    var markers = view.TrackedContacts.Where(c => c.IsOperator && c.Blip.Image?.RsiState == "tank").ToArray();
                    if (tile is not { } expected)
                    {
                        Assert.That(markers, Is.Empty);
                        return;
                    }

                    Assert.That(markers.Single().Blip.Indices, Is.EqualTo(expected));
                    Assert.That(view.Scene!.OperatorPosition, Is.EqualTo((Vector2) expected + new Vector2(0.5f)));
                });
            }

            await CheckMarker(new Vector2i(-4, 2));
            await Server.WaitAssertion(() =>
            {
                Assert.That(Server.System<GridVehicleMoverSystem>().TryShoveVehicle(tank, _actor, Vector2.UnitY), Is.True);
            });
            await Pair.RunSeconds(1);
            await CheckMarker(new Vector2i(-4, 3));
            await Server.WaitPost(() => Server.System<SharedTransformSystem>().SetCoordinates(_actor,
                new EntityCoordinates(_upper, new Vector2(-6.5f))));
            await Pair.RunSeconds(1);
            await CheckMarker(null);
        }
        finally
        {
            await Server.WaitPost(() =>
            {
                _ui.CloseUi(_actor, TacticalMapUserUi.Key, _actor);
                Server.PlayerMan.SetAttachedEntity(session, original);
                if (tank.IsValid()) SEntMan.DeleteEntity(tank);
            });
            await Client.WaitPost(() => config.SetCVar(CCVars.CMUTacMapClassic, previous));
            await Pair.RunUntilSynced();
        }
    }
}
