using System.Net;
using System.Text.RegularExpressions;
using Moq;
using Robust.Shared.Network;
using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.Cmtv;
using Content.Server.GameTicking;
using Content.Shared.CCVar;
using Content.Shared.Chat;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Ghost.Components;
using Robust.Shared.Player;

namespace Content.IntegrationTests.CMU14.Cmtv;

[TestFixture]
public sealed class CmtvTest : GameTest
{
    public override PoolSettings PoolSettings => new() { InLobby = true, Dirty = true };

    [Test]
    public async Task LinkRequiresBothIdentitiesAndCanOnlyBeRedeemedOnce()
    {
        await Server.WaitAssertion(() =>
        {
            var tv = Server.System<CmtvSystem>();
            Server.CfgMan.SetCVar(CCVars.CmtvApiToken, "integration-only");
            var account = new NetUserId(Guid.NewGuid());
            var session = new Mock<ICommonSession>();
            session.SetupGet(s => s.AuthType).Returns(LoginType.LoggedIn);
            session.SetupGet(s => s.UserId).Returns(account);
            var notice = tv.StartLink(session.Object, "camera_viewer");
            var code = Regex.Match(notice, "[0-9A-F]{16}").Value;
            Assert.That(code, Has.Length.EqualTo(16));
            var cmd = new CmtvCommand("link", code, "123", "other_viewer", false);
            Assert.That(tv.Command(cmd).Item1, Is.EqualTo(HttpStatusCode.BadRequest));
            cmd = cmd with { Username = "Camera_Viewer" };
            Assert.That(tv.Command(cmd).Item1, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(tv.Command(cmd).Item1, Is.EqualTo(HttpStatusCode.BadRequest));
            tv.SetSubscribers([123]);
            Assert.That(tv.IsSubscriber(account), Is.True);
            tv.SetSubscribers([]);
            Assert.That(tv.IsSubscriber(account), Is.False);
        });
    }

    [Test]
    public async Task CameraHonorsPriorityNoticeHandoffAndBodyChanges()
    {
        var map = await Pair.CreateTestMap();
        var camera = ServerSession!;
        var subjects = await Server.AddDummySessions(2);
        var tv = Server.System<CmtvSystem>();
        var ticker = Server.System<GameTicker>();
        await Server.WaitPost(() =>
        {
            Server.CfgMan.SetCVar(CCVars.CmtvCamera, camera.UserId.ToString());
            Server.CfgMan.SetCVar(CCVars.CmtvStreamUrl, "https://example.org/cmtv");
            ticker.StartRound();
        });
        await Pair.RunSeconds(2);

        EntityUid fighter = default, speaker = default, ghost = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(camera.AttachedEntity.HasValue, Is.True, "camera should join automatically");
            ghost = camera.AttachedEntity!.Value;
            Assert.That(SEntMan.HasComponent<GhostComponent>(ghost), Is.True);
            Assert.That(SEntMan.HasComponent<GhostHearingComponent>(ghost), Is.False);
            fighter = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            speaker = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            Server.PlayerMan.SetAttachedEntity(subjects[0], fighter);
            Server.PlayerMan.SetAttachedEntity(subjects[1], speaker);
            SEntMan.EventBus.RaiseLocalEvent(speaker, new EntitySpokeEvent(speaker, "Over here!", null, null), true);
            var hit = new DamageSpecifier();
            hit.DamageDict["Slash"] = 3;
            Server.System<DamageableSystem>().TryChangeDamage(speaker, hit, true, origin: fighter);
            Assert.That(tv.Command(new CmtvCommand("changeperspective", null, "42", "viewer", false)).Item1,
                Is.EqualTo(HttpStatusCode.Forbidden));
        });
        await Pair.RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<EyeComponent>(ghost).Target, Is.Null, "warning must precede the first shot");
            Assert.That(tv.Handoff(subjects[1]), Is.False, "only the selected person may decline");
            Assert.That(tv.Handoff(subjects[0]), Is.True, "combat outranks speech");
        });
        await Pair.RunSeconds(9);
        await Server.WaitAssertion(() => Assert.That(SEntMan.GetComponent<EyeComponent>(ghost).Target, Is.Null));
        await Pair.RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<EyeComponent>(ghost).Target, Is.EqualTo(speaker));
            Assert.That(tv.Handoff(subjects[1]), Is.True);
            Assert.That(SEntMan.GetComponent<EyeComponent>(ghost).Target, Is.Null, "handoff must cut the feed immediately");
            // A new character cannot bypass the per-account exclusion.
            var replacement = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            Server.PlayerMan.SetAttachedEntity(subjects[1], replacement);
            SEntMan.EventBus.RaiseLocalEvent(replacement, new EntitySpokeEvent(replacement, "Hello", null, null), true);
            Assert.That(tv.Command(new CmtvCommand("getmobs", null, "42", "viewer", false)).Item1,
                Is.EqualTo(HttpStatusCode.NotFound));
            Server.CfgMan.SetCVar(CCVars.CmtvCamera, "");
            Assert.That(SEntMan.HasComponent<GhostHearingComponent>(ghost), Is.True);
        });
    }
}
