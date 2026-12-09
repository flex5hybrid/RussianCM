using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Cassette;
using Content.Shared.CMU14.Cassette;
using Content.Shared.Inventory;
using Robust.Shared.Audio.Components;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.Cassette;

[TestFixture]
public sealed class CMUCassetteAutoplayTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = """
    - type: entity
      parent: RMCCassetteTapeBase
      id: CMUTestCassetteTapeThreeSongs
      components:
      - type: CassetteTape
        songs:
        - /Audio/_RMC14/Lobby/Super_Nova_In_The_Catacombs.ogg
        - /Audio/_RMC14/Lobby/shadowinthesilvernebula.ogg
        - /Audio/_RMC14/Lobby/Super_Nova_In_The_Catacombs.ogg
    """;

    [Test]
    public async Task AutoplayAdvancesWrapsAndCanBeTurnedOff()
    {
        var map = await Pair.CreateTestMap();
        EntityUid player = default;
        EntityUid lastStream = default;
        NetEntity playerNet = default;

        await Server.WaitAssertion(() =>
        {
            var user = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, user);
            player = SEntMan.SpawnEntity("RMCCassettePlayer", map.GridCoords);
            var tape = SEntMan.SpawnEntity("CMUTestCassetteTapeThreeSongs", map.GridCoords);

            var comp = SEntMan.GetComponent<CassettePlayerComponent>(player);
            var containers = Server.System<SharedContainerSystem>();
            var slot = containers.EnsureContainer<ContainerSlot>(player, comp.ContainerId);
            Assert.That(containers.Insert(tape, slot), Is.True);
            Assert.That(Server.System<InventorySystem>().TryEquip(user, player, "ears", force: true), Is.True);

            var autoplay = SEntMan.GetComponent<CMUCassetteAutoplayComponent>(player);
            Assert.That(autoplay.Enabled, Is.False, "autoplay starts off");
            Server.System<CMUCassetteAutoplaySystem>().SetEnabled((player, autoplay), true, user);

            SEntMan.EventBus.RaiseLocalEvent(player, new CassettePlayPauseActionEvent { Performer = user });
            Assert.That(comp.State, Is.EqualTo(AudioState.Playing));
            Assert.That(comp.Tape, Is.EqualTo(0));
            Assert.That(comp.AudioStream, Is.Not.Null, "the server plays tape songs for the wearer");
            lastStream = comp.AudioStream!.Value;
            playerNet = SEntMan.GetNetEntity(player);
        });

        await Pair.RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            var clientPlayer = CEntMan.GetEntity(playerNet);
            Assert.That(CEntMan.GetComponent<CMUCassetteAutoplayComponent>(clientPlayer).Enabled, Is.True,
                "the toggle is networked to the client");
        });

        // The song ending despawns its audio entity, like TimedDespawn does at the end of the track.
        foreach (var expected in new[] { 1, 2, 0 })
        {
            await Server.WaitPost(() => SEntMan.DeleteEntity(lastStream));
            await Pair.RunTicksSync(3);
            await Server.WaitAssertion(() =>
            {
                var comp = SEntMan.GetComponent<CassettePlayerComponent>(player);
                Assert.That(comp.Tape, Is.EqualTo(expected), "autoplay moves to the next song and wraps after the last");
                Assert.That(comp.State, Is.EqualTo(AudioState.Playing));
                Assert.That(comp.AudioStream, Is.Not.Null.And.Not.EqualTo(lastStream));
                Assert.That(SEntMan.EntityExists(comp.AudioStream!.Value), Is.True);
                lastStream = comp.AudioStream.Value;
            });
        }

        await Server.WaitPost(() =>
        {
            var autoplay = SEntMan.GetComponent<CMUCassetteAutoplayComponent>(player);
            Server.System<CMUCassetteAutoplaySystem>().SetEnabled((player, autoplay), false);
            SEntMan.DeleteEntity(lastStream);
        });
        await Pair.RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            var comp = SEntMan.GetComponent<CassettePlayerComponent>(player);
            Assert.That(comp.Tape, Is.EqualTo(0), "with autoplay off the song just ends, as before");
            Assert.That(comp.AudioStream, Is.EqualTo(lastStream));
        });
    }
}
