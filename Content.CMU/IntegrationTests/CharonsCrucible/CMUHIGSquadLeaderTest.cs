using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Marines;
using Content.Shared._RMC14.Marines.Squads;
using Content.Shared.CMU14.Squads;
using Content.Shared.Inventory;
using Content.Shared.Radio.Components;
using Content.Shared.Roles;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.CMU14.CharonsCrucible;

/// <summary>
/// HIG promoted to lead their squad from the overwatch console keep a HIG icon and only gain HIG radio, and get
/// their own icon back when someone else takes over.
/// </summary>
[TestFixture]
public sealed class CMUHIGSquadLeaderTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    private static readonly SpriteSpecifier.Rsi MarineLeaderIcon =
        new(new ResPath("_RMC14/Interface/cm_job_icons.rsi"), "hudsquad_leader_a");

    [Test]
    public async Task HIGLeadersKeepHIGIconsAndRadio()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var squads = Server.System<SquadSystem>();
            var marines = Server.System<SharedMarineSystem>();
            Assert.That(squads.TryEnsureSquad("CMUSquadLasalleHIG", out var squad), Is.True);

            var operatorBody = SpawnMember("CMUJobLasalleHIGOperator", "CMUJobLasalleHIGOperator", squad);
            var commander = SpawnMember("CMUJobLasalleHIGOperationsCommander", "CMUJobLasalleHIGOperationsCommander", squad);

            // an operator leads with the HIG Team Leader icon, not the marine one the console offers
            squads.PromoteSquadLeader((operatorBody, SEntMan.GetComponent<SquadMemberComponent>(operatorBody)), operatorBody, MarineLeaderIcon);
            var icon = marines.GetMarineIcon(operatorBody).Icon as SpriteSpecifier.Rsi;
            Assert.That(icon?.RsiState, Is.EqualTo("ls_leader"));
            AssertOnlyHIGChannels(operatorBody);

            // the commander keeps their own icon; promoting them stands the operator down
            squads.PromoteSquadLeader((commander, SEntMan.GetComponent<SquadMemberComponent>(commander)), commander, MarineLeaderIcon);
            Assert.That(SEntMan.HasComponent<CMUKeepJobIconComponent>(commander), Is.True);
            Assert.That(marines.GetMarineIcon(commander).Icon, Is.Not.EqualTo(MarineLeaderIcon));
            AssertOnlyHIGChannels(commander);

            Assert.That(SEntMan.HasComponent<SquadLeaderComponent>(operatorBody), Is.False);
            var operatorIcon = marines.GetMarineIcon(operatorBody).Icon as SpriteSpecifier.Rsi;
            Assert.That(operatorIcon?.RsiState, Is.Not.EqualTo("ls_leader"), "the operator's icon goes back");

            EntityUid SpawnMember(EntProtoId body, ProtoId<JobPrototype> job, Entity<SquadTeamComponent> team)
            {
                var uid = SEntMan.SpawnAtPosition(body, map.GridCoords);
                var inventory = Server.System<InventorySystem>();
                if (inventory.TryGetSlotEntity(uid, "ears", out var worn))
                    SEntMan.DeleteEntity(worn);

                var headset = SEntMan.SpawnAtPosition("CMUHeadsetDistressLasalleHIG", map.GridCoords);
                Assert.That(inventory.TryEquip(uid, headset, "ears", silent: true, force: true));

                squads.AssignSquad(uid, (team.Owner, team.Comp), job);
                return uid;
            }
        });
    }

    private void AssertOnlyHIGChannels(EntityUid leader)
    {
        var leaderComp = SEntMan.GetComponent<SquadLeaderComponent>(leader);
        Assert.That(leaderComp.Headset, Is.Not.Null);
        var channels = SEntMan.GetComponent<EncryptionKeyHolderComponent>(leaderComp.Headset!.Value).Channels;
        Assert.That(channels.Contains("CMULasalleHIG"), Is.True);
        Assert.That(channels.Contains("MarineCommand"), Is.False, "no marine command net");
        Assert.That(channels.Contains("MarineJTAC"), Is.False, "no marine JTAC net");
    }
}
