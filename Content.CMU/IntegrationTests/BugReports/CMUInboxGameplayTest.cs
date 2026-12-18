using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._RMC14.Dropship;
using Content.Server._RMC14.Rules;
using Content.Server.CMU14.Round;
using Content.Server.CMU14.Ops.ThirdParty;
using Content.Server.CMU14.Round.Antags.Rider;
using Content.Server.CMU14.Yautja;
using Content.Server.Construction;
using Content.Server.Ghost.Roles.Components;
using Content.Server.Shuttles.Events;
using Content.Shared._RMC14.CCVar;
using Content.Shared._RMC14.Dropship;
using Content.Shared._RMC14.Language.Components;
using Content.Shared._RMC14.Marines.Skills;
using Content.Shared._RMC14.Rules;
using Content.Shared._RMC14.Xenonids.Construction.Tunnel;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared.Actions;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.CMU14.DamageTracking;
using Content.Shared.CMU14.Threats;
using Content.Shared.CMU14.Xenomorphs.Pathogen.Walker;
using Content.Shared.CMU14.Yautja;
using Content.Shared.Inventory;
using Content.Shared.Mind;
using Content.Shared.Mobs.Systems;
using Content.Shared.Mobs;
using Content.Shared.Radio.Components;
using Content.Shared.Roles;
using Content.Shared.Shuttles.Components;
using Content.Shared.Tools.Components;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Whitelist;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.CMU14.BugReports;

[TestFixture]
public sealed class CMUInboxGameplayTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    [TestCase(true)]
    [TestCase(false)]
    public async Task NeomorphsInheritOnlyMapTunnels(bool deferredVote)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var prime = SSpawnAtPosition("CMXenoHive", map.GridCoords);
            var pathogen = SSpawnAtPosition("CMUPathogenHive", map.GridCoords);
            var original = SSpawnAtPosition("XenoTunnel", map.GridCoords);
            var round = Server.System<AuRoundSystem>();
            var threat = SProtoMan.Index<ThreatPrototype>("NeomorphsThreat");
            round.SetSelectedThreat(deferredVote ? null : threat);
            Server.System<CMDistressSignalRuleSystem>().SetFriendlyHives(prime, pathogen);
            var mapped = Server.System<EntityLookupSystem>().GetEntitiesInRange<XenoTunnelComponent>(map.GridCoords, 2f)
                .Single(t => t.Owner != original);
            var tunnels = Server.System<XenoTunnelSystem>();
            Assert.That(tunnels.TryPlaceTunnel(prime, "New xeno tunnel",
                map.GridCoords.Offset(new System.Numerics.Vector2(3, 0)), out var dug), Is.True);

            if (deferredVote)
                round.SetSelectedThreat(threat);

            var hives = Server.System<SharedXenoHiveSystem>();
            Assert.That(hives.GetHive(mapped.Owner)?.Owner, Is.EqualTo(pathogen));
            Assert.That(hives.GetHive(dug!.Value)?.Owner, Is.EqualTo(prime));
            Assert.That(tunnels.TryGetHiveTunnelName(mapped, out var name), Is.True);
            Assert.That(tunnels.TryPlaceTunnel(prime, name,
                map.GridCoords.Offset(new System.Numerics.Vector2(5, 0)), out _), Is.True,
                "The old hive must release the transferred name");
        });
    }

    [Test]
    public async Task ClaimingAWalkerCancelsThePreviousOfferTimeout()
    {
        var map = await Pair.CreateTestMap();
        EntityUid body = default;
        EntityUid claimant = default;
        await Server.WaitAssertion(() =>
        {
            body = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var walker = SEntMan.EnsureComponent<CMUPathogenWalkerComponent>(body);
            walker.OfferExpiresAt = Server.ResolveDependency<IGameTiming>().CurTime + TimeSpan.FromMilliseconds(100);
            var minds = Server.System<SharedMindSystem>();
            claimant = minds.CreateMind(null);
            minds.TransferTo(claimant, body);
            Assert.That(walker.OfferResolved, Is.True);
            Assert.That(walker.OfferExpiresAt, Is.Null);
        });
        await Server.WaitRunTicks(20);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<SharedMindSystem>().TryGetMind(body, out var current, out _), Is.True);
            Assert.That(current, Is.EqualTo(claimant));
            Assert.That(SEntMan.HasComponent<GhostTakeoverAvailableComponent>(body), Is.False);
        });
    }

    [Test]
    public async Task StationAisKnowHumanLanguagesAndStartInEnglish()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            foreach (var id in new[] { "AU14AICoreApolloCivilian", "AU14AICoreApolloGOVFOR", "AU14AICoreApolloOPFOR",
                         "AU14AICoreFARTHURGOVFOR", "AU14AICoreFARTHUROPFOR", "AU14AICoreMUTHURCivilian" })
            {
                var core = SSpawnAtPosition(id, map.GridCoords);
                var language = SEntMan.GetComponent<LanguageComponent>(core);
                Assert.That(language.CurrentLanguage?.Id, Is.EqualTo("English"), id);
                Assert.That(language.DefaultLanguage?.Id, Is.EqualTo("English"), id);
                Assert.That(language.UnderstoodLanguages.Any(l => l.Id == "Russian"), Is.True, id);
                Assert.That(language.SpokenLanguages.Any(l => l.Id == "Binary"), Is.True, id);
            }
        });
    }

    [TestCase("AU14JobUPPGROMSquadleader")]
    [TestCase("AU14UPPGROMRRUSquadleader")]
    public async Task GromLeadersCanUseTheirMedicalRig(string prototype)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var leader = SSpawnAtPosition(prototype, map.GridCoords);
            var skills = Server.System<SkillsSystem>();
            Assert.That(skills.GetSkill(leader, "RMCSkillMedical"), Is.EqualTo(2));
            Assert.That(skills.GetSkill(leader, "RMCSkillLeadership"), Is.EqualTo(3));
            Assert.That(skills.GetSkill(leader, "RMCSkillSurgery"), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task CallInLeadersReceiveOrdersAndTheirTeamsReceiveMapIcons()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var actions = Server.System<SharedActionsSystem>();
            foreach (var role in new[]
                     {
                         "RUMCJobUPPMercLeader", "CMUJobUSArmyIntelOfficer", "CMUJobUPPLineLeader",
                         "CMUJobLasalleSurvMedicalTechnician",
                     })
            {
                var member = SSpawnAtPosition(role, map.GridCoords);
                var ids = actions.GetActions(member)
                    .Select(a => SEntMan.GetComponent<MetaDataComponent>(a.Owner).EntityPrototype?.ID).ToList();
                Assert.That(ids, Does.Contain("ActionMarineMove"), role);
                Assert.That(ids, Does.Contain("ActionMarineHold"), role);
                Assert.That(ids, Does.Contain("ActionMarineFocus"), role);
            }

            var unisc = SProtoMan.EnumeratePrototypes<JobPrototype>().Where(job => job.RoundForce == "UNISC").ToList();
            Assert.That(unisc, Is.Not.Empty);
            foreach (var job in unisc)
                Assert.That(job.RoundComponents.ContainsKey("TacticalMapIcon"), Is.True, job.ID);
        });
    }

    [Test]
    public async Task CalledMilitaryPoliceCanEnterTheBrig()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            foreach (var role in new[] { "CMUJobUSCMMPTeamLeader", "CMUJobUSCMMPOfficer", "CMUJobUSCMMPOfficerShotgun" })
            {
                var member = SSpawnAtPosition(role, map.GridCoords);
                Assert.That(Server.System<SharedIdCardSystem>().TryFindIdCard(member, out var card), Is.True);
                var tags = SEntMan.GetComponent<AccessComponent>(card).Tags;
                Assert.That(tags.Contains("AU14AccessGovforSecurity"), Is.True, role);
                Assert.That(tags.Contains("AU14AccessOpforSecurity"), Is.False, role);
                Assert.That(tags.Contains("AU14AccessGovforCommand"), Is.False, role);
                Assert.That(tags.Contains("AU14AccessGovforPilot"), Is.False, role);
            }
        });
    }

    [Test]
    public async Task UppLineSyntheticHasAHeadsetAndUnderstandsSyntheticLanguages()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var synth = SSpawnAtPosition("CMUJobUPPLineSynthetic", map.GridCoords);
            var inventory = Server.System<InventorySystem>();
            Assert.That(inventory.TryGetSlotEntity(synth, "ears", out var headset), Is.True);
            Assert.That(SEntMan.HasComponent<HeadsetComponent>(headset), Is.True);
            Assert.That(inventory.TryGetSlotEntity(synth, "outerClothing", out var armor), Is.True);
            Assert.That(SEntMan.GetComponent<MetaDataComponent>(armor!.Value).EntityPrototype?.ID, Is.EqualTo("RMCArmorSPPSupportSynth"));
            var language = SEntMan.GetComponent<LanguageComponent>(synth);
            Assert.That(language.SpokenLanguages.Any(l => l.Id == "Binary"), Is.True);
            Assert.That(language.SpokenLanguages.Any(l => l.Id == "Portuguese"), Is.True);
            Assert.That(language.DefaultLanguage?.Id, Is.EqualTo("Russian"));
        });
    }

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
            foreach (var prototype in new[] { "RMCGrenadeCustomMetalFoam", "RMCGrenadeCustomWeedkiller", "RMCGrenadeMFHS", // RuCM changes
                         "CMUBosenmoriExact1e98e9912db920c6", "CMUBosenmoriFunctional1e98e9912db920c6", // RuCM changes
                         "CMUBosenmoriExact59c8c1df0cd831df", "CMUBosenmoriFunctional59c8c1df0cd831df" }) // RuCM changes
            { // RuCM changes
                var service = SEntMan.SpawnEntity(prototype, map.GridCoords); // RuCM changes
                Assert.That(whitelist.IsWhitelistPass(provider.Whitelist, service), Is.True, prototype); // RuCM changes
            } // RuCM changes
            Assert.That(whitelist.IsWhitelistPass(provider.Whitelist, casing), Is.False);
            foreach (var node in new[] { "caseWithPayload", "grenade", "caseWithTrigger", "grenade", "start" })
            {
                Assert.That(construction.ChangeNode(casing, null, node), Is.True);
                Assert.That(whitelist.IsWhitelistPass(provider.Whitelist, casing), Is.False, node); // RuCM changes — CFB-06
            }
        });
    }
}
