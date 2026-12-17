using Content.Server.Humanoid;
using Content.Server.CMU14.Round.Antags.ColonyBounty;
using Robust.Shared.Maths;
using System.Collections.Generic;
using Content.Server.Antag;
using Content.Server.Antag.Components;
using Content.Shared.Antag;
using Content.Shared.Roles;
using Content.Shared.Stacks;
using Content.Shared.Station;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Atmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.CMU14.Yautja;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Verbs;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.CMU14.BugReports;

[TestFixture]
public sealed class CMUInboxFollowupTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    [Test]
    public async Task CleanserUtilityVerbDissolvesSelectedItem()
    {
        var map = await Pair.CreateTestMap();
        EntityUid bag = default;
        EntityUid vial = default;
        await Server.WaitAssertion(() =>
        {
            var user = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            SEntMan.EnsureComponent<YautjaTechAuthorizedComponent>(user);
            vial = SSpawnAtPosition("CMUYautjaCleanserGelVial", map.GridCoords);
            bag = SSpawnAtPosition("RMCSatchelSPP", map.GridCoords);
            Assert.That(Server.System<SharedHandsSystem>().TryPickup(user, vial), Is.True);
            var verbs = Server.System<SharedVerbSystem>().GetLocalVerbs(bag, user, typeof(UtilityVerb));
            verbs.Single(v => v.Text == Loc.GetString("cmu-yautja-cleanser-verb")).Act!();
        });
        await Server.WaitRunTicks(230);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<YautjaDissolvingComponent>(bag), Is.True);
            Assert.That(SEntMan.HasComponent<YautjaDissolvingComponent>(vial), Is.False);
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task AmbientHeatRespectsPyroGear(bool protectedWearer)
    {
        var map = await Pair.CreateTestMap();
        EntityUid mob = default;
        await Server.WaitAssertion(() =>
        {
            mob = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            if (protectedWearer)
            {
                var armor = SSpawnAtPosition("CMArmorM35", map.GridCoords);
                Assert.That(Server.System<InventorySystem>().TryEquip(mob, armor, "outerClothing", force: true), Is.True);
            }

            var fire = Server.System<SharedRMCFlammableSystem>();
            Assert.That(fire.CanBeIgnited(mob, mob, 1), Is.EqualTo(!protectedWearer));
            Assert.That(fire.CanBeIgnited(mob, mob, 1, true), Is.True);
            var heat = new TileFireEvent(2000f, 100f);
            SEntMan.EventBus.RaiseLocalEvent(mob, ref heat);
        });

        await Server.WaitRunTicks(3);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<FlammableComponent>(mob).OnFire, Is.EqualTo(!protectedWearer)));
    }

    private IEnumerable<EntityUid> Contents(EntityUid uid)
    {
        yield return uid;
        if (!SEntMan.TryGetComponent<ContainerManagerComponent>(uid, out var manager))
            yield break;

        foreach (var container in manager.Containers.Values)
        foreach (var contained in container.ContainedEntities)
        foreach (var item in Contents(contained))
            yield return item;
    }

    [TestCase("StrikeOrganizer", "AU14StrikeOrganizerBackpack", "CMUStrikePetition")]
    [TestCase("CorporateSpy", "AU14IDCardCorporateSpy", "CMUCorporateDataLink")]
    [TestCase("BountyHunter", "AU14BeltBrowneFilled", "RMCSpaceCash1000")]
    public async Task OccupiedJobSlotsRetainAdditionalGear(string role, string first, string second)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var mob = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var equip = Server.System<SharedStationSpawningSystem>();
            equip.EquipStartingGear(mob, SProtoMan.Index<StartingGearPrototype>("AU14GearOrbitalArbiter"));
            var def = SProtoMan.Index<AntagSpecifierPrototype>(role);
            equip.EquipStartingGear(mob, def.StartingGear);
            var rule = SEntMan.SpawnEntity(null, MapCoordinates.Nullspace);
            var selection = SEntMan.AddComponent<AntagSelectionComponent>(rule);
            var ev = new AfterAntagEntitySelectedEvent(null, mob, (rule, selection), def);
            SEntMan.EventBus.RaiseLocalEvent(rule, ref ev, true);
            var items = Server.System<InventorySystem>().GetHandOrInventoryEntities(mob)
                .SelectMany(Contents).ToList();
            var prototypes = items.Select(i => SEntMan.GetComponent<MetaDataComponent>(i).EntityPrototype?.ID).ToList();
            Assert.That(prototypes, Does.Contain(first));
            Assert.That(prototypes, Does.Contain("CMUMobilePhone"));
            Assert.That(prototypes, Does.Contain("AU14BriefcaseLawBundle"));
            if (role == "BountyHunter")
            {
                var dollars = items.Where(i => SEntMan.TryGetComponent<StackComponent>(i, out var stack)
                        && stack.StackTypeId.Id == "Dollar")
                    .Sum(i => SEntMan.GetComponent<StackComponent>(i).Count);
                Assert.That(dollars, Is.EqualTo(2050));
            }
            else
                Assert.That(prototypes.Count(id => id == second), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task FullHandsAndMissingStorageUseCarriedBag()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var mob = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var equip = Server.System<SharedStationSpawningSystem>();
            equip.EquipStartingGear(mob, SProtoMan.Index<StartingGearPrototype>("AU14GearOrbitalArbiter"));
            equip.EquipStartingGear(mob, new StartingGearPrototype
            {
                Inhand = ["AU14StampLLiaison"],
                Storage = { ["belt"] = ["CMStampApproved"] },
            });
            var inventory = Server.System<InventorySystem>();
            var carried = inventory.GetHandOrInventoryEntities(mob).SelectMany(Contents)
                .Select(i => SEntMan.GetComponent<MetaDataComponent>(i).EntityPrototype?.ID).ToList();
            Assert.That(carried, Does.Contain("AU14StampLLiaison"));
            Assert.That(carried, Does.Contain("CMStampApproved"));
        });
    }

    [TestCase("RMCGrenadeSpecEquipmentCase")]
    [TestCase("RMCSharpSpecEquipmentCase")]
    [TestCase("RMCMK481ShotgunCase")]
    [TestCase("AU14HAZOPSShotgunCase")]
    public async Task ProtectiveSetComesWithSpecialistCase(string id)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var kit = SSpawnAtPosition(id, map.GridCoords);
            var items = Contents(kit).Select(i => SEntMan.GetComponent<MetaDataComponent>(i).EntityPrototype?.ID).ToList();
            Assert.That(items.Count(i => i == "RMCArmorM3G4"), Is.EqualTo(1));
            Assert.That(items.Count(i => i == "RMCArmorHelmetM3G4"), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task WitnessKeepsMostVisibleTraits()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var subject = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var witness = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var appearance = Server.System<HumanoidOrganAppearanceSystem>();
            appearance.TrySetSkinColor(subject, Color.White);
            appearance.TrySetSkinColor(witness, Color.Black);
            appearance.TrySetEyeColor(subject, Color.Red);
            appearance.TrySetEyeColor(witness, Color.Blue);
            var system = Server.System<SuspectDescriptionSystem>();
            var expected = system.Describe(subject, null).Split(", ");
            Assert.That(expected.Length, Is.GreaterThanOrEqualTo(2));
            for (var i = 0; i < 100; i++)
            {
                var actual = system.Describe(subject, witness).Split(", ");
                Assert.That(actual.Length, Is.EqualTo(expected.Length));
                Assert.That(actual.Where((field, index) => field != expected[index]).Count(), Is.LessThanOrEqualTo(1));
            }
        });
    }

    [Test]
    public async Task FullKitDoesNotLeakAtSpawn()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var mob = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var hands = Server.System<SharedHandsSystem>();
            for (var i = 0; i < 2; i++)
                Assert.That(hands.TryPickupAnyHand(mob, SSpawnAtPosition("CMStampApproved", map.GridCoords)), Is.True);

            Server.System<SharedStationSpawningSystem>().EquipStartingGear(mob, new StartingGearPrototype
            {
                Inhand = ["AU14StampLLiaison"],
                Storage = { ["back"] = ["RMCBeltSecurityWeYaFilled", "CMStampApproved"] },
            });

            var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
            while (query.MoveNext(out _, out var meta, out var xform))
            {
                if (xform.ParentUid == map.Grid.Owner)
                    Assert.That(meta.EntityPrototype?.ID, Is.Not.AnyOf("AU14StampLLiaison", "RMCBeltSecurityWeYaFilled", "CMStampApproved"));
            }
        });
    }

    [Test]
    public async Task BarricadeUpgradeRequiresAnUncontestedEdge()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var upgrades = Server.System<Content.Shared._RMC14.Construction.Upgrades.RMCUpgradeSystem>();
            var first = SSpawnAtPosition("CMBarricadeMetal", map.GridCoords);
            Assert.That(upgrades.CanUpgradeInPlace(first), Is.True);
            var second = SSpawnAtPosition("CMBarricadeMetal", map.GridCoords);
            Assert.That(upgrades.CanUpgradeInPlace(second), Is.False);
            SEntMan.DeleteEntity(first);
            Server.System<SharedTransformSystem>().Unanchor(second);
            Assert.That(upgrades.CanUpgradeInPlace(second), Is.False);
        });
    }

    [Test]
    public async Task CollisionProtectionDependsOnObstacleAndVehicle()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var movement = Server.System<Content.Shared.Vehicle.GridVehicleMoverSystem>();
            var vehicle = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var barrier = SSpawnAtPosition("CMBarricadeMetalDoor", map.GridCoords);
            var cabinet = SSpawnAtPosition("CMFilingCabinet", map.GridCoords);
            var resin = SSpawnAtPosition("WallXenoResin", map.GridCoords);
            Assert.That(movement.CMUIgnoresImpactDamage(vehicle, barrier), Is.True);
            Assert.That(movement.CMUIgnoresImpactDamage(vehicle, cabinet), Is.False);
            Server.System<Content.Shared.Tag.TagSystem>().AddTag(vehicle, "VehicleHeavy");
            Assert.That(movement.CMUIgnoresImpactDamage(vehicle, cabinet), Is.True);
            Assert.That(movement.CMUIgnoresImpactDamage(vehicle, barrier), Is.True);
            Assert.That(movement.CMUIgnoresImpactDamage(vehicle, resin), Is.False);
        });
    }

    [Test]
    public async Task CipheringAlwaysHasThreeDistinctProperties()
    {
        await Server.WaitAssertion(() =>
        {
            var generator = Server.System<Content.Server.CMU14.Chemistry.Reagents.ServerReagentGeneratorSystem>();
            var prepare = generator.GetType().GetMethod("PrepareProperties",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            for (var i = 0; i < 32; i++)
            {
                generator.UnfoldedCombinations.Remove("Ciphering");
                prepare.Invoke(generator, null);
                var recipe = generator.UnfoldedCombinations["Ciphering"];
                Assert.That(recipe, Has.Count.EqualTo(3));
                Assert.That(recipe.Distinct().Count(), Is.EqualTo(3));
                Assert.That(recipe.Last(), Is.EqualTo("Encrypted"));
            }
        });
    }
}
