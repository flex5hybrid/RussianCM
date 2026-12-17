using Content.IntegrationTests.Fixtures;
using Content.Server._RMC14.Dropship;
using Content.Server.CMU14.Ops.ThirdParty;
using Content.Server.CMU14.Round.Antags.Rider;
using Content.Server.CMU14.Yautja;
using Content.Server.Construction;
using Content.Server.Ghost.Roles.Components;
using Content.Server.Shuttles.Events;
using Content.Shared._RMC14.CCVar;
using Content.Shared._RMC14.Dropship;
using Content.Shared._RMC14.Rules;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.CMU14.DamageTracking;
using Content.Shared.CMU14.Threats;
using Content.Shared.CMU14.Yautja;
using Content.Shared.Inventory;
using Content.Shared.Mobs.Systems;
using Content.Shared.Mobs;
using Content.Shared.Radio.Components;
using Content.Shared.Shuttles.Components;
using Content.Shared.Tools.Components;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Whitelist;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.BugReports;

[TestFixture]
public sealed class CMUInboxGameplayTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    [TestCase("CMUJobUSArmyIntelOfficer", "govfor", "radioGovforIntel", "radioOpforIntel")]
    [TestCase("CMUJobUSArmyIntelAnalyst", "opfor", "radioOpforIntel", "radioGovforIntel")]
    public async Task IntelPairReceivesOnlyTheCallingSidesCredentials(string job, string side, string ownChannel, string otherChannel)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var member = SEntMan.SpawnEntity(job, map.GridCoords);
            var caller = Server.System<CMUThirdPartyCallerSystem>();
            caller.IssueCommunications(member, side, ThirdPartyCallerCommunications.Intelligence);
            caller.IssueCommunications(member, side, ThirdPartyCallerCommunications.Intelligence);
            Assert.That(SEntMan.GetComponent<CMUThirdPartyAnnouncementReceiverComponent>(member).Faction, Is.EqualTo(side));
            Assert.That(Server.System<InventorySystem>().TryGetSlotEntity(member, "ears", out var headset), Is.True);
            var holder = SEntMan.GetComponent<EncryptionKeyHolderComponent>(headset!.Value);
            Assert.That(holder.Channels.Contains(ownChannel), Is.True);
            Assert.That(holder.Channels.Contains(otherChannel), Is.False);
            Assert.That(holder.KeyContainer.ContainedEntities.Count, Is.EqualTo(2));
            Assert.That(Server.System<SharedIdCardSystem>().TryFindIdCard(member, out var card), Is.True);
            var tags = SEntMan.GetComponent<AccessComponent>(card).Tags;
            Assert.That(tags.Contains("CMUAccessGovforIntelRoom"), Is.EqualTo(side == "govfor"));
            Assert.That(tags.Contains("AU14AccessGovforCommand"), Is.False);
        });
    }

    [Test]
    public async Task RiderChoosesAnOpenPlanetsideVent()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            SEntMan.EnsureComponent<RMCPlanetComponent>(map.Grid);
            var pipe = SEntMan.SpawnEntity("RMCGasPipeHalf", map.GridCoords);
            var rules = Server.System<RiderRuleSystem>();
            Assert.That(rules.FindIsolatedPlanetVent(), Is.EqualTo(pipe));
            var weld = SEntMan.EnsureComponent<WeldableComponent>(pipe);
            weld.IsWelded = true;
            Assert.That(rules.FindIsolatedPlanetVent(), Is.Null);
            weld.IsWelded = false;
            SEntMan.SpawnEntity("WallSolid", map.GridCoords);
            Assert.That(rules.FindIsolatedPlanetVent(), Is.Null);
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task OnlyReturningSurvivorShuttlesRetireTheirOnboardRoles(bool survivors)
    {
        var ship = await Pair.CreateTestMap();
        var ground = await Pair.CreateTestMap();
        EntityUid aboard = default;
        EntityUid ashore = default;
        await Server.WaitAssertion(() =>
        {
            Server.ResolveDependency<IConfigurationManager>().SetCVar(RMCCVars.ThirdPartyDropshipReusable, true);
            aboard = SEntMan.SpawnEntity("CMUJobUSArmyIntelOfficer", ship.GridCoords);
            ashore = SEntMan.SpawnEntity("CMUJobUSArmyIntelAnalyst", ground.GridCoords);
            Assert.That(SEntMan.HasComponent<GhostRoleComponent>(aboard), Is.True);
            var pad = SEntMan.SpawnEntity("CMDropshipDestinationThirdPartyReturn", ground.GridCoords);
            Server.System<SharedDropshipSystem>().SetDestinationShip(pad, ship.Grid.Owner);
            var destination = SEntMan.EnsureComponent<ThirdPartyDropshipReturnDestinationComponent>(pad);
            destination.Shuttle = ship.Grid.Owner;
            destination.RetireOnReturn = survivors;
            destination.SurvivorRoles.UnionWith([aboard, ashore]);

            var arrival = new DropshipRelayedEvent<FTLCompletedEvent>(new(ship.Grid.Owner, ship.MapUid), ship.Grid.Owner);
            SEntMan.EventBus.RaiseLocalEvent(pad, ref arrival);
        });
        await RunTicksSync(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<PreventFTLComponent>(ship.Grid), Is.EqualTo(survivors));
            Assert.That(SEntMan.HasComponent<GhostRoleComponent>(aboard), Is.EqualTo(!survivors));
            Assert.That(SEntMan.HasComponent<GhostRoleComponent>(ashore), Is.True);
        });
    }

    [TestCase(true, 1)]
    [TestCase(false, 0)]
    public async Task SelfInflictedDeathCreditsOnlyThePreviousHunter(bool hunterWasLast, int expectedScore)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var hunter = SEntMan.SpawnEntity("CMUMobYautja", map.GridCoords);
            var prey = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            if (hunterWasLast)
                SEntMan.EnsureComponent<CMULastDamagedByComponent>(prey).Origin = hunter;

            var initial = SEntMan.EnsureComponent<YautjaTrophyRecordComponent>(hunter).Score;
            Server.System<MobStateSystem>().ChangeMobState(prey, MobState.Dead, origin: prey);
            Assert.That(SEntMan.GetComponent<YautjaTrophyRecordComponent>(hunter).Score, Is.EqualTo(initial + expectedScore));
        });
    }

    [Test]
    public async Task ThirtyMillimeterLauncherRejectsImprovisedPayloads() // RuCM changes — CFB-06
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var casing = SEntMan.SpawnEntity("RMCCustomGrenade", map.GridCoords);
            var launcher = SEntMan.SpawnEntity("RMCAttachmentU1GrenadeLauncher", map.GridCoords);
            var provider = SEntMan.GetComponent<BallisticAmmoProviderComponent>(launcher);
            var whitelist = Server.System<EntityWhitelistSystem>();
            var construction = Server.System<ConstructionSystem>();
            var service = SEntMan.SpawnEntity("RMCGrenadeCustomMetalFoam", map.GridCoords); // RuCM changes — CFB-06: utility ammunition remains compatible.
            Assert.That(whitelist.IsWhitelistPass(provider.Whitelist, service), Is.True); // RuCM changes — CFB-06
            Assert.That(whitelist.IsWhitelistPass(provider.Whitelist, casing), Is.False);
            foreach (var node in new[] { "caseWithPayload", "grenade", "caseWithTrigger", "grenade", "start" })
            {
                Assert.That(construction.ChangeNode(casing, null, node), Is.True);
                Assert.That(whitelist.IsWhitelistPass(provider.Whitelist, casing), Is.False, node); // RuCM changes — CFB-06
            }
        });
    }
}
