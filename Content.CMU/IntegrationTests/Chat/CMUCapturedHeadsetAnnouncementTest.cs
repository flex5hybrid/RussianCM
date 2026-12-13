using Content.IntegrationTests.Fixtures;
using Content.Server._RMC14.Marines;
using Content.Shared._RMC14.Marines;
using Content.Shared._RMC14.Marines.Announce;
using Content.Shared._RMC14.Survivor;
using Content.Shared.Radio.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.Chat;

/// <summary>
/// Whoever wears a captured headset on a faction's net hears that faction's announcements, whatever side they are on.
/// </summary>
[TestFixture]
public sealed class CMUCapturedHeadsetAnnouncementTest : GameTest
{
    [Test]
    public async Task WhoeverWearsACapturedHeadsetHearsItsFaction()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var announce = Server.System<MarineAnnounceSystem>();

            EntityUid Listener(string channel)
            {
                var mob = SEntMan.SpawnAtPosition("CMMobHuman", map.GridCoords);
                SEntMan.EnsureComponent<ActiveRadioComponent>(mob).Channels.Add(channel);
                return mob;
            }

            var colonist = Listener("radioGovforCommand");
            var bare = SEntMan.SpawnAtPosition("CMMobHuman", map.GridCoords);
            var survivor = Listener("radioOpforCommand");
            SEntMan.EnsureComponent<RMCSurvivorComponent>(survivor);
            var clf = Listener("radioGovforCommand");
            SEntMan.EnsureComponent<MarineComponent>(clf).Faction = "clf";
            var govfor = Listener("radioOpforCommand");
            SEntMan.EnsureComponent<MarineComponent>(govfor).Faction = "govfor";
            var hig = Listener("radioGovforCommand");
            SEntMan.EnsureComponent<CMUAnnouncementGroupMemberComponent>(hig).Groups.Add("LasalleHIG");
            var lasalleCaptor = Listener("CMULasalleHIG");

            Assert.Multiple(() =>
            {
                Assert.That(announce.IsEavesdropping(colonist, "govfor"), Is.True, "a colonist with a GOVFOR headset");
                Assert.That(announce.IsEavesdropping(colonist, "opfor"), Is.False, "the headset carries no OPFOR net");
                Assert.That(announce.IsEavesdropping(bare, "govfor"), Is.False, "no headset");
                Assert.That(announce.IsEavesdropping(survivor, "opfor"), Is.True, "a survivor with an OPFOR headset");
                Assert.That(announce.IsEavesdropping(clf, "govfor"), Is.True, "CLF with a GOVFOR headset");
                Assert.That(announce.IsEavesdropping(govfor, "opfor"), Is.True, "GOVFOR with an OPFOR headset");
                Assert.That(announce.IsEavesdropping(hig, "govfor"), Is.True, "HIG with a GOVFOR headset");
                Assert.That(announce.IsEavesdropping(lasalleCaptor, "lasalle"), Is.True, "a colonist with a HIG headset");
                Assert.That(announce.IsEavesdropping(colonist, "weyu"), Is.False, "a faction with no net");
            });
        });
    }
}
