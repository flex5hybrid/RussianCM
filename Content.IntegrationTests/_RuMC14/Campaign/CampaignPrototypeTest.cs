using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.Threats;
using Content.Shared._RuMC14.Broadcast;
using Content.Shared.CMU14.Threats;
using Content.Shared.Dataset;
using Content.Shared.Roles;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests._RuMC14.Campaign;

public sealed class CampaignPrototypeTest : GameTest
{
    [Test]
    public async Task SurvivorRosterScalesAndIsCapped()
    {
        await Server.WaitAssertion(() =>
        {
            var prototypes = Server.ResolveDependency<IPrototypeManager>();
            var roster = prototypes.Index<PartySpawnPrototype>("CMUBosenmoriColonistsSpawn");
            Assert.Multiple(() =>
            {
                Assert.That(ThreatVoteSelection.CalculateBodyCount(roster, 20).Total, Is.EqualTo(4));
                Assert.That(ThreatVoteSelection.CalculateBodyCount(roster, 40).Total, Is.EqualTo(6));
                Assert.That(ThreatVoteSelection.CalculateBodyCount(roster, 200).Total, Is.EqualTo(7));
            });
        });
    }

    [Test]
    public async Task EmbassyCredentialsAndBroadcastAssetsAreRegistered()
    {
        await Server.WaitAssertion(() =>
        {
            var prototypes = Server.ResolveDependency<IPrototypeManager>();
            foreach (var embassy in new[] { "CCA", "ICSC", "TWE", "UA", "UPP" })
            {
                var job = prototypes.Index<JobPrototype>($"RuCMJobEmbassyIntelligence{embassy}");
                Assert.That(job.Whitelisted, Is.True, embassy);
            }

            var station = SEntMan.Spawn("RuCMBroadcastTransmitter");
            try
            {
                Assert.That(SEntMan.GetComponent<BroadcastRadioComponent>(station).Catalog.Count, Is.GreaterThan(0));
            }
            finally
            {
                SEntMan.DeleteEntity(station);
            }
        });
    }

    [Test]
    public async Task InsurgentBoardUsesItsOwnAccessAndIsPhysicallyAnchored()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var board = SEntMan.SpawnEntity("RuCMInsurgentBoard", map.GridCoords);
            Assert.That(SEntMan.GetComponent<TransformComponent>(board).Anchored, Is.True);
            Assert.That(SEntMan.HasComponent<Content.Shared.Access.Components.AccessReaderComponent>(board), Is.False);
            Assert.That(SEntMan.HasComponent<Content.Server.Destructible.DestructibleComponent>(board), Is.True);
        });
    }

    [Test]
    public async Task EverySerialKillerStoryHasAPrivateMotiveAndPublicLead()
    {
        await Server.WaitAssertion(() =>
        {
            var prototypes = Server.ResolveDependency<IPrototypeManager>();
            var loc = Server.ResolveDependency<ILocalizationManager>();
            var data = prototypes.Index<DatasetPrototype>("RuMCSerialKillerCases");
            Assert.That(data.Values, Is.Unique.And.Count.GreaterThanOrEqualTo(3));
            foreach (var scenario in data.Values)
            {
                Assert.That(loc.HasString($"rucm-serial-killer-motive-{scenario}"), Is.True);
                Assert.That(loc.HasString($"rucm-serial-killer-lead-{scenario}"), Is.True);
            }
        });
    }
}
