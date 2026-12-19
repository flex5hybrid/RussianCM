using Content.Client.CMU14.Audio;
using Content.IntegrationTests.Fixtures;
using Content.Server.Power.Components;
using Content.Shared._RMC14.Areas;
using Content.Shared.CMU14;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Room = Content.Client.CMU14.Audio.CMUShipAmbienceSystem.Room;

namespace Content.IntegrationTests.CMU14.PlanetSky;

[TestFixture]
public sealed class CMUShipAmbienceTest : GameTest
{
    [Test]
    public async Task TransformerTracksLocalPowerAndDisappearsWhenRemoved()
    {
        var map = await Pair.CreateTestMap();
        var session = ServerSession!;
        var previous = session.AttachedEntity;
        EntityUid transformer = default;
        try
        {
            await Server.WaitAssertion(() =>
            {
                SEntMan.EnsureComponent<ShipFactionComponent>(map.Grid.Owner);
                transformer = SEntMan.SpawnEntity("RMCPropPowerTransformer", map.GridCoords);
                var listener = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
                Server.PlayerMan.SetAttachedEntity(session, listener);
            });
            await Check(true, true);
            await Server.WaitAssertion(() =>
            {
                var receiver = SEntMan.EnsureComponent<ApcPowerReceiverComponent>(transformer);
                receiver.NeedsPower = true;
                receiver.PowerDisabled = true;
                SEntMan.Dirty(transformer, receiver);
            });
            await Check(false, false);
            await Server.WaitAssertion(() => SEntMan.RemoveComponent<ApcPowerReceiverComponent>(transformer));
            await Check(true, true);
            await Server.WaitAssertion(() => SEntMan.DeleteEntity(transformer));
            await Check(true, false);
        }
        finally
        {
            await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(session, previous));
        }

        async Task Check(bool powered, bool present)
        {
            await Pair.RunUntilSynced();
            await Pair.RunSeconds(0.8f);
            await Client.WaitAssertion(() =>
            {
                var ambience = Client.System<CMUFacilityAudioSystem>();
                Assert.That(ambience.Powered, Is.EqualTo(powered));
                Assert.That(ambience.LocalMachine.HasValue, Is.EqualTo(present));
            });
        }
    }

    [Test]
    public async Task ClientFollowsCarrierAreasAndLeavesShip()
    {
        var map = await Pair.CreateTestMap();
        var session = ServerSession!;
        var previous = session.AttachedEntity;
        try
        {
            await Server.WaitAssertion(() =>
            {
                SEntMan.EnsureComponent<ShipFactionComponent>(map.Grid.Owner);
                var areas = SEntMan.EnsureComponent<AreaGridComponent>(map.Grid.Owner);
                Server.System<AreaSystem>().ReplaceArea(areas, Vector2i.Zero, "AU14AreaUSSGeorgeBushGeneratorRoom");
                var listener = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
                Server.PlayerMan.SetAttachedEntity(session, listener);
            });
            await Check(Room.Engineering);

            await Server.WaitAssertion(() =>
            {
                var areas = SEntMan.GetComponent<AreaGridComponent>(map.Grid.Owner);
                Server.System<AreaSystem>().ReplaceArea(areas, Vector2i.Zero, "AU14AreaUSSGeorgeBushMedbay");
                SEntMan.Dirty(map.Grid.Owner, areas);
            });
            await Check(Room.Medical);
            await Client.WaitAssertion(() => Assert.That(Client.System<CMUShipAmbienceSystem>().Hijacked, Is.False));
            await Server.WaitAssertion(() =>
                SEntMan.EnsureComponent<Content.Shared.CMU14.Audio.CMUHijackAcousticsComponent>(map.MapUid));
            await Check(Room.Medical);
            await Client.WaitAssertion(() => Assert.That(Client.System<CMUShipAmbienceSystem>().Hijacked, Is.True));

            await Server.WaitAssertion(() => SEntMan.RemoveComponent<ShipFactionComponent>(map.Grid.Owner));
            await Check(Room.OffShip);
        }
        finally
        {
            await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(session, previous));
        }

        async Task Check(Room expected)
        {
            await Pair.RunUntilSynced();
            await Pair.RunTicksSync(20);
            await Client.WaitAssertion(() =>
                Assert.That(Client.System<CMUShipAmbienceSystem>().CurrentRoom, Is.EqualTo(expected)));
        }
    }
}
