using Content.IntegrationTests.Fixtures;
using Content.Server.Administration.Managers;
using Content.Server.CMU14.Administration;
using Content.Shared.CMU14.Administration;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.CMU14.Chat;

public sealed class CMULocalLoocMuteTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task MuteAppliesOnlyToSelectedLocalPlayersForFiveMinutes()
    {
        var map = await Pair.CreateTestMap();
        var admin = ServerSession!;
        var players = await Server.AddDummySessions(3);
        var nearby = players[0];
        var offscreen = players[1];
        var distant = players[2];
        var admins = Server.ResolveDependency<IAdminManager>();
        var timing = Server.ResolveDependency<IGameTiming>();
        var mute = Server.System<CMULocalLoocMuteSystem>();
        var selected = new HashSet<NetUserId> { admin.UserId, nearby.UserId, distant.UserId };

        await Server.WaitPost(() =>
        {
            foreach (var player in players.Append(admin))
            {
                var offset = player == distant ? new Vector2(200, 0) : Vector2.Zero;
                Server.PlayerMan.SetAttachedEntity(player, SSpawnAtPosition("CMMobHuman", map.GridCoords.Offset(offset)));
            }
            admins.DeAdmin(admin);
        });

        async Task Press()
        {
            await Client.WaitPost(() => CEntMan.EntityNetManager.SendSystemNetworkMessage(new CMULocalLoocMuteEvent(selected)));
            await Pair.RunUntilSynced();
        }

        bool Cancelled(ICommonSession session, InGameOOCChatType channel)
        {
            var attempt = new InGameOocMessageAttemptEvent(session, channel);
            SEntMan.EventBus.RaiseLocalEvent(session.AttachedEntity!.Value, ref attempt, true);
            return attempt.Cancelled;
        }

        await Press();
        await Server.WaitAssertion(() =>
        {
            Assert.That(Cancelled(nearby, InGameOOCChatType.Looc), Is.False);
            admins.ReAdmin(admin);
        });

        await Press();
        await Server.WaitAssertion(() =>
        {
            var now = timing.RealTime;
            var remaining = mute.Remaining(nearby.UserId, now);
            Assert.That(remaining, Is.InRange(TimeSpan.FromMinutes(4.5), TimeSpan.FromMinutes(5)));
            Assert.That(mute.Remaining(nearby.UserId, now + remaining), Is.EqualTo(TimeSpan.Zero));
            Server.PlayerMan.SetAttachedEntity(nearby, SSpawnAtPosition("CMMobHuman", map.GridCoords.Offset(new Vector2(200, 0))));
            Assert.That(Cancelled(nearby, InGameOOCChatType.Looc), Is.True);
            Assert.That(Cancelled(nearby, InGameOOCChatType.Dead), Is.False);
            Assert.That(Cancelled(admin, InGameOOCChatType.Looc), Is.False);
            Assert.That(Cancelled(offscreen, InGameOOCChatType.Looc), Is.False);
            Assert.That(Cancelled(distant, InGameOOCChatType.Looc), Is.False);
        });
    }
}
