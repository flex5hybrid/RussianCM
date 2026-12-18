using Content.IntegrationTests.Fixtures;
using Content.Server._RuMC14.Broadcast;
using Content.Shared._RuMC14.Broadcast;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests._RuMC14.Broadcast;

public sealed class BroadcastReceptionTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task TextOnlyStationDoesNotMaskMusicOrOtherAnnouncements()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var listener = ServerSession!;
            var body = SSpawnAtPosition("MobHuman", map.GridCoords);
            Server.PlayerMan.SetAttachedEntity(listener, body);
            var broadcast = SEntMan.System<BroadcastRadioSystem>();

            EntityUid Device(string prototype, string channel)
            {
                var uid = SSpawnAtPosition(prototype, map.GridCoords);
                var device = SEntMan.GetComponent<BroadcastRadioComponent>(uid);
                device.Channel = channel;
                device.Enabled = true;
                return uid;
            }

            var news = Device("RuCMBroadcastTransmitter", "RuCMBroadcastNews");
            var music = Device("RuCMBroadcastTransmitter", "RuCMBroadcastMusic");
            var station = SEntMan.GetComponent<BroadcastRadioComponent>(music);
            station.Track = "Constellations";
            station.EndsAt = TimeSpan.MaxValue;
            Device("RuCMBroadcastReceiver", "RuCMBroadcastNews");
            Device("RuCMBroadcastReceiver", "RuCMBroadcastMusic");
            var loud = Device("RuCMBroadcastReceiver", "RuCMBroadcastMusic");
            SEntMan.GetComponent<BroadcastRadioComponent>(loud).VolumeIndex = 2;

            var audio = broadcast.GatherReception();
            Assert.That(audio[listener.UserId].Station, Is.EqualTo(music));
            Assert.That(audio[listener.UserId].Volume, Is.EqualTo(2));
            foreach (var sender in new[] { news, music })
            {
                var text = broadcast.GatherReception(sender);
                Assert.That(text, Has.Count.EqualTo(1));
                Assert.That(text[listener.UserId].Station, Is.EqualTo(sender));
            }

            station.Track = null;
            Assert.That(broadcast.GatherReception(), Is.Empty);
        });
    }
}
