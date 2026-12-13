using System.Numerics;
using Content.Server._RMC14.MapInsert;
using Content.Server.CMU14.Ops.ThirdParty;
using Content.Server.CMU14.Round;
using Content.Server.CMU14.Round.Nightmare;
using Content.Server.CMU14.Threats.Mobs.WorkingJoe;
using Content.Server.GameTicking.Presets;
using Content.Server.Ghost.Roles.Components;
using Content.Shared._RMC14.Rules;
using Content.Shared.CCVar;
using Content.Shared.CMU14.Threats;
using Content.Shared.NPC;
using Robust.UnitTesting.Pool;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Shared.Doors.Components;
using Content.Shared._RMC14.Atmos;
using Content.Shared._RMC14.Clothing;
using Content.Shared.Foldable;
using Content.Shared.Hands.EntitySystems;
using Content.Shared._RMC14.Fireman;
using Content.Shared.Damage.Systems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Weapons.Melee;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Content.Shared.CMU14.Threats.Mobs.WorkingJoe;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting;

namespace Content.IntegrationTests.CMU14.Threats;

[TestFixture]
public sealed class CMUWorkingJoeHostileTest
{
    [TestPrototypes]
    private const string Prototypes = """
        - type: entity
          parent: RMCPodDoor
          id: CMUTestJoePryPodDoor
          components:
          - type: Occluder
            enabled: false
          - type: Door
            pryTime: 1
            occludes: false # closing re-enables a door's occluder: the Joe must see the human to go for the door

        - type: entity
          parent: CMAirlockGlass
          id: CMUTestJoePoweredPublicDoor
          components:
          - type: ApcPowerReceiver
            needsPower: false
          - type: AccessReader
            access: [["CMAccessColonyPublic"]]

        - type: entity
          parent: CMUTestJoePoweredPublicDoor
          id: CMUTestJoePoweredEngineeringDoor
          components:
          - type: AccessReader
            access: [["CMAccessColonyEngineering"]]

        - type: entity
          parent: CMUDoubleDoorCharonsCrucibleGlassTeal
          id: CMUTestJoePoweredPublicDoubleDoor
          components:
          - type: ApcPowerReceiver
            needsPower: false
          - type: AccessReader
            access: [["CMAccessColonyPublic"]]

        - type: entity
          parent: CMUMobWorkingJoeHostile
          id: CMUTestJoeAlwaysJacked
          components:
          - type: CMUHostileWorkingJoe
            rareWeapon: AU14MaintenanceJackSpecialAdmin
            rareWeaponChance: 1

        - type: entity
          parent: CMUMobWorkingJoeHostile
          id: CMUTestJoeAlwaysKeyed
          components:
          - type: CMUHostileWorkingJoe
            resetKeyChance: 1
        """;

    private static readonly EntProtoId[] Slots =
    {
        CMUSurvivorJoeSystem.Friendly,
        CMUSurvivorJoeSystem.FriendlyHazmat,
        CMUSurvivorJoeSystem.Hostile,
        CMUSurvivorJoeSystem.HostileHazmat,
        "CMUMobWorkingJoeSurvivorLasalle",
        "CMUMobWorkingJoeSurvivorRogueLasalle",
    };

    private static readonly string[] JoeUniforms =
    {
        "AU14JoeHazmat",
        "CMJumpsuitAverageJoe",
        "CMUJoeHazmatFire",
        "CMUJoeHazmatFireOveralls",
        "CMUJoeHazmatFireOverallsPatch",
    };

    private static readonly HumanoidVisualLayers[] HeadLayers =
    {
        HumanoidVisualLayers.Head,
        HumanoidVisualLayers.Eyes,
        HumanoidVisualLayers.Hair,
        HumanoidVisualLayers.FacialHair,
        HumanoidVisualLayers.Snout,
    };

    [TestCase(0, 6, 2, 0)]
    [TestCase(5, 6, 2, 0)]
    [TestCase(6, 6, 2, 1)]
    [TestCase(13, 6, 2, 2)]
    [TestCase(40, 6, 2, 2)]
    [TestCase(40, 6, 0, 0)]
    public void SlotCountScalesWithSurvivorsAndCaps(int survivors, int perSurvivors, int max, int expected)
    {
        Assert.That(CMUSurvivorJoeSystem.GetSlotCount(survivors, perSurvivors, max), Is.EqualTo(expected));
    }

    [TestCase("ColonyFall", "CMUMobWorkingJoeSurvivorRogueLasalle")]
    [TestCase("DistressSignal", "CMUMobWorkingJoeSurvivorLasalle")]
    [TestCase("Insurgency", "CMUMobWorkingJoeSurvivorLasalle")]
    public async Task OnlyColonyFallCanGenerateRogueSurvivorJoes(string preset, string expected)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var entities = pair.Server.EntMan;
            var prototypes = pair.Server.ProtoMan;
            entities.System<AuRoundSystem>().SetPreset(prototypes.Index<GamePresetPrototype>(preset));
            // a planet with no survivorjoehostilechance of its own: a pooled server keeps the last test's planet
            Assert.That(entities.System<AuRoundSystem>().SetPlanet("AUPlanetSorokyne"), Is.True);

            var config = pair.Server.ResolveDependency<IConfigurationManager>();
            config.SetCVar(CCVars.SurvivorJoeEnabled, true);
            config.SetCVar(CCVars.SurvivorJoePerSurvivors, 1);
            config.SetCVar(CCVars.SurvivorJoeMax, 1);
            config.SetCVar(CCVars.SurvivorJoeHostileChance, 1f);

            var survivor = entities.SpawnAtPosition(null, map.GridCoords);
            var party = prototypes.Index<ThirdPartyPrototype>("CMULasalleSurvLarge");
            var spawned = new CMUSurvivorPartySpawnedEvent(party, [survivor]);
            entities.EventBus.RaiseEvent(EventSource.Local, ref spawned);

            var joe = entities.QueryEntities<CMUSurvivorJoeSlotComponent>().Single();
            Assert.That(entities.GetComponent<MetaDataComponent>(joe.Owner).EntityPrototype?.ID, Is.EqualTo(expected));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HIGRollsOneRoundInFiveAndCanBeForced()
    {
        await using var pair = await PoolManager.GetServerClient();
        await pair.Server.WaitAssertion(() =>
        {
            var factory = pair.Server.ResolveDependency<IComponentFactory>();
            var planet = pair.Server.ProtoMan.Index<EntityPrototype>("CMUPlanetCharonsCrucible");
            Assert.That(planet.TryGetComponent<RMCPlanetMapPrototypeComponent>(out var map, factory), Is.True);
            var scenarios = map!.NightmareScenarios!;
            var scenario = scenarios.Single(s => s.ScenarioName == "lasalle_merc");
            Assert.That(scenario.ScenarioProbability, Is.EqualTo(0.2f).Within(0.0001f));

            var inserts = pair.Server.System<MapInsertSystem>();
            pair.Server.System<CMUForcedNightmareSystem>().Force(scenario.ScenarioName);
            Assert.That(inserts.SelectMapScenario(scenarios), Is.EqualTo(scenario.ScenarioName));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HostileJoeIsHostileToHumansButNotXenos()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var faction = entMan.System<NpcFactionSystem>();
            var joe = entMan.SpawnEntity("CMUMobWorkingJoeHostile", map.GridCoords);

            Assert.That(entMan.HasComponent<CMUHostileWorkingJoeComponent>(joe));
            Assert.That(entMan.HasComponent<HTNComponent>(joe));
            Assert.That(entMan.HasComponent<FactionExceptionComponent>(joe));
            Assert.That(faction.IsFactionHostile("CMUHostileWorkingJoe", "AUColonist"), Is.True);
            Assert.That(faction.IsFactionHostile("CMUHostileWorkingJoe", "GOVFOR"), Is.True);
            Assert.That(faction.IsFactionHostile("CMUHostileWorkingJoe", "RMCXeno"), Is.False);

            entMan.DeleteEntity(joe);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task UntakenSlotsDespawn()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var slots = new List<EntityUid>();

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var timing = server.ResolveDependency<IGameTiming>();
            foreach (var proto in Slots)
            {
                var slot = entMan.SpawnEntity(proto, map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
                Assert.That(entMan.HasComponent<GhostRoleComponent>(slot), $"{proto} should be a ghost role");
                entMan.GetComponent<CMUSurvivorJoeSlotComponent>(slot).ExpiresAt = timing.CurTime;
                slots.Add(slot);
            }
        });

        await pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            foreach (var slot in slots)
                Assert.That(server.EntMan.Deleted(slot), "an untaken survivor Joe slot should despawn");

            Assert.That(server.EntMan.Count<CMUHostileWorkingJoeComponent>(), Is.Zero,
                "untaken slots must not turn into hostile NPCs");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task IdleJoeWanders()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await LayFloor(server, map);

        EntityUid joe = default;
        Vector2 start = default;
        await server.WaitAssertion(() =>
        {
            joe = server.EntMan.SpawnEntity("CMUMobWorkingJoeHostile", map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            start = server.System<SharedTransformSystem>().GetWorldPosition(joe);
        });

        var moved = false;
        for (var i = 0; i < 40 && !moved; i++)
        {
            await pair.RunTicksSync(30);
            await server.WaitPost(() =>
            {
                var now = server.System<SharedTransformSystem>().GetWorldPosition(joe);
                moved = (now - start).Length() > 1.5f;
            });
        }

        await server.WaitAssertion(() =>
        {
            var htn = server.EntMan.GetComponent<HTNComponent>(joe);
            var canMove = server.System<Content.Shared.ActionBlocker.ActionBlockerSystem>().CanMove(joe);
            Assert.That(server.EntMan.HasComponent<ActiveNPCComponent>(joe), "hostile Joe NPC should be awake");
            Assert.That(moved, $"idle hostile Joe never wandered off its spawn tile (canMove: {canMove}, plan: {htn.Plan?.CurrentOperator.GetType().Name ?? "none"})");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task JoeChasesHumanWithRedEyes()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await LayFloor(server, map);

        EntityUid joe = default;
        EntityUid human = default;
        await server.WaitAssertion(() =>
        {
            joe = server.EntMan.SpawnEntity("CMUMobWorkingJoeHostile", map.GridCoords.Offset(new Vector2(-4.5f, 0.5f)));
            human = server.EntMan.SpawnEntity("CMMobHuman", map.GridCoords.Offset(new Vector2(3.5f, 0.5f)));
        });

        var hunting = false;
        for (var i = 0; i < 20 && !hunting; i++)
        {
            await pair.RunTicksSync(30);
            await server.WaitPost(() => hunting = server.EntMan.GetComponent<CMUHostileWorkingJoeComponent>(joe).EyesRed);
        }

        // Give it a few seconds to close in.
        await pair.RunTicksSync(90);

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var xform = server.System<SharedTransformSystem>();
            Assert.That(hunting, "Joe should turn its eyes red once it targets a human");
            var gap = (xform.GetWorldPosition(joe) - xform.GetWorldPosition(human)).Length();
            Assert.That(gap, Is.LessThan(7f), "Joe should walk towards the human it targets");
            var htn = entMan.GetComponent<HTNComponent>(joe);
            Assert.That(htn.Blackboard.TryGetValue<EntityUid>("Target", out var target, entMan) && target == human,
                "Joe should target the human");

            // Losing the target turns the eyes back.
            entMan.DeleteEntity(human);
        });

        var calm = false;
        for (var i = 0; i < 20 && !calm; i++)
        {
            await pair.RunTicksSync(30);
            await server.WaitPost(() => calm = !server.EntMan.GetComponent<CMUHostileWorkingJoeComponent>(joe).EyesRed);
        }

        Assert.That(calm, "Joe eyes should go back to normal once the target is gone");
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task JoeUniformsHaveNoSleeveOrJacketToggles()
    {
        await using var pair = await PoolManager.GetServerClient();
        var protoMan = pair.Server.ProtoMan;
        var factory = pair.Server.ResolveDependency<IComponentFactory>();

        foreach (var id in JoeUniforms)
        {
            var proto = protoMan.Index<EntityPrototype>(id);
            // The fire suits' hood is the one toggle a Joe uniform keeps.
            if (proto.TryGetComponent<RMCClothingFoldableComponent>(out var foldable, factory))
            {
                Assert.That(foldable.Types.Select(t => t.Prefix), Is.EquivalentTo(new[] { "hood" }), $"{id} still has the sleeve/jacket toggles");
            }
            Assert.That(proto.Components.ContainsKey(factory.GetComponentName<FoldableComponent>()), Is.False, $"{id} still folds");
        }

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task LasalleSurvivorPartiesGetLasalleJoes()
    {
        await using var pair = await PoolManager.GetServerClient();
        var joes = pair.Server.System<CMUSurvivorJoeSystem>();

        Assert.That(joes.GetVariants("CMULasalleSurvLarge")?.ID, Is.EqualTo("Lasalle"));
        Assert.That(joes.GetVariants("CMULasalleSurvSmall")?.ID, Is.EqualTo("Lasalle"));
        Assert.That(joes.GetVariants("SomeOtherSurvivorParty")?.ID, Is.EqualTo("Default"));

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task LasalleJoesWearALasalleDutyUniform()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var inventory = entMan.System<InventorySystem>();
            foreach (var (proto, allowed) in new[]
                     {
                         ("CMUMobWorkingJoeHostileLasalle", JoeUniforms),
                         ("CMUMobWorkingJoeSurvivorLasalle", JoeUniforms[1..]),
                         ("CMUMobWorkingJoeSurvivorRogueLasalle", JoeUniforms[1..]),
                     })
            {
                for (var i = 0; i < 6; i++)
                {
                    var joe = entMan.SpawnEntity(proto, map.GridCoords);
                    Assert.That(inventory.TryGetSlotEntity(joe, "jumpsuit", out var suit), $"{proto} spawned without a uniform");
                    var suitId = entMan.GetComponent<MetaDataComponent>(suit!.Value).EntityPrototype?.ID;
                    Assert.That(allowed, Does.Contain(suitId), $"{proto} wore {suitId}");
                    entMan.DeleteEntity(joe);
                }
            }

            Assert.That(entMan.GetComponent<CMUSurvivorJoeSlotComponent>(entMan.SpawnEntity("CMUMobWorkingJoeSurvivorRogueLasalle", map.GridCoords)).Greeting,
                Is.Not.Null, "the rogue Lasalle Joe should greet its player");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DistressSpawnersStayEmptyOutsideDistressSignal()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        await server.WaitPost(() =>
        {
            server.EntMan.SpawnEntity("CMUSpawnerRandomHostileWorkingJoe", map.GridCoords);
            server.EntMan.SpawnEntity("CMUSpawnerRandomHostileWorkingJoeLasalle", map.GridCoords);
        });
        await pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
            Assert.That(server.EntMan.Count<CMUHostileWorkingJoeComponent>(), Is.Zero,
                "Distress Signal Joe spawners must not spawn without the Distress Signal rule"));

        await pair.CleanReturnAsync();
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task JoePriesUnpoweredPodlockOnlyWithCrowbar(bool crowbar)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        // A one-tile corridor with an unpowered podlock in the middle: the only way to the human is through it.
        await server.WaitPost(() =>
        {
            var maps = server.System<SharedMapSystem>();
            for (var x = -6; x <= 6; x++)
                maps.SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);
        });

        EntityUid joe = default;
        EntityUid door = default;
        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            door = entMan.SpawnEntity("CMUTestJoePryPodDoor", map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            joe = entMan.SpawnEntity("CMUMobWorkingJoeHostile", map.GridCoords.Offset(new Vector2(-4.5f, 0.5f)));
            var human = entMan.SpawnEntity("CMMobHuman", map.GridCoords.Offset(new Vector2(4.5f, 0.5f)));
            entMan.System<SharedTransformSystem>().AnchorEntity(human);

            var steering = entMan.System<NPCSteeringSystem>();
            Assert.That(steering.FindPryingTool(joe), Is.Not.Null, "hostile Joe should carry a crowbar");
            if (!crowbar)
            {
                while (steering.FindPryingTool(joe) is { } tool)
                    entMan.DeleteEntity(tool);

                // the rare maintenance jack (5%) is handed over on the first update and pries doors too
                entMan.GetComponent<CMUHostileWorkingJoeComponent>(joe).PendingWeapon = null;
            }
        });

        var opened = false;
        for (var i = 0; i < 30 && !opened; i++)
        {
            await pair.RunTicksSync(30);
            await server.WaitPost(() => opened = server.EntMan.GetComponent<DoorComponent>(door).State is DoorState.Open or DoorState.Opening);
        }

        await server.WaitAssertion(() =>
        {
            if (crowbar)
                Assert.That(opened, "Joe with a crowbar should pry the unpowered podlock to reach the human");
            else
                Assert.That(opened, Is.False, "Joe without a crowbar must not get through the podlock");
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>
    ///     Regression: Joes used to circle in front of airlocks without ever stopping to pry them.
    ///     Glass doors, so the Joe sees the human through them; the test map has no power.
    /// </summary>
    [TestCase("CMAirlockGlass", false)]
    [TestCase("CMDoubleDoorGenericGlass", true)]
    public async Task JoePriesThroughUnpoweredAirlock(string doorProto, bool doubleDoor)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        await server.WaitPost(() =>
        {
            var maps = server.System<SharedMapSystem>();
            for (var x = -6; x <= 6; x++)
            {
                maps.SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);
                if (doubleDoor)
                    maps.SetTile(map.Grid, new Vector2i(x, 1), map.Tile.Tile);
            }
        });

        EntityUid joe = default;
        EntityUid human = default;
        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            entMan.SpawnEntity(doorProto, map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            if (doubleDoor)
                entMan.SpawnEntity(doorProto, map.GridCoords.Offset(new Vector2(0.5f, 1.5f)));

            joe = entMan.SpawnEntity("CMUMobWorkingJoeHostile", map.GridCoords.Offset(new Vector2(-4.5f, 0.5f)));
            human = entMan.SpawnEntity("CMMobHuman", map.GridCoords.Offset(new Vector2(4.5f, 0.5f)));
            entMan.System<SharedTransformSystem>().AnchorEntity(human);
        });

        var through = false;
        for (var i = 0; i < 40 && !through; i++)
        {
            await pair.RunTicksSync(15);
            await server.WaitPost(() => through = server.System<SharedTransformSystem>().GetWorldPosition(joe).X > 1.5f);
        }

        await server.WaitAssertion(() => Assert.That(through, $"Joe should stop, pry the unpowered {doorProto} and walk through"));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task JoeHazmatUniformsHideTheWholeHead()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var inventory = entMan.System<InventorySystem>();
            foreach (var id in JoeUniforms)
            {
                var human = entMan.SpawnEntity("CMMobHuman", map.GridCoords);
                if (inventory.TryGetSlotEntity(human, "jumpsuit", out var old))
                    entMan.DeleteEntity(old);

                var uniform = entMan.SpawnEntity(id, map.GridCoords);
                Assert.That(inventory.TryEquip(human, uniform, "jumpsuit", silent: true, force: true), $"could not equip {id}");

                var hiddenLayers = entMan.GetComponent<HideableHumanoidLayersComponent>(human).HiddenLayers;
                foreach (var layer in HeadLayers)
                {
                    var hidden = hiddenLayers.ContainsKey(layer);
                    if (id == "CMJumpsuitAverageJoe")
                        Assert.That(hidden, Is.False, $"the janitor uniform should leave {layer} alone");
                    else
                        Assert.That(hidden, $"{id} should hide the wearer's {layer}");
                }

                entMan.DeleteEntity(human);
            }
        });

        await pair.CleanReturnAsync();
    }

    [TestCase("CMUJoeHazmatFire")]
    [TestCase("CMUJoeHazmatFireOveralls")]
    [TestCase("CMUJoeHazmatFireOverallsPatch")]
    public async Task FireJoeHoodLowersAndRaises(string id)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var inventory = entMan.System<InventorySystem>();
            var clothing = entMan.System<RMCClothingSystem>();
            var human = entMan.SpawnEntity("CMMobHuman", map.GridCoords);
            if (inventory.TryGetSlotEntity(human, "jumpsuit", out var old))
                entMan.DeleteEntity(old);

            var uniform = entMan.SpawnEntity(id, map.GridCoords);
            Assert.That(inventory.TryEquip(human, uniform, "jumpsuit", silent: true, force: true), $"could not equip {id}");

            var foldable = entMan.GetComponent<RMCClothingFoldableComponent>(uniform);
            var hood = foldable.Types.Single(t => t.Prefix == "hood");
            var hidden = entMan.GetComponent<HideableHumanoidLayersComponent>(human).HiddenLayers;

            clothing.TryToggleFold((uniform, foldable), hood, human);
            Assert.That(foldable.ActivatedPrefix, Is.EqualTo("hood"));
            Assert.That(entMan.GetComponent<Content.Shared.Clothing.Components.ClothingComponent>(uniform).EquippedPrefix, Is.EqualTo("hood"));
            foreach (var layer in HeadLayers)
            {
                Assert.That(hidden.ContainsKey(layer), Is.False, $"lowering the hood should show the wearer's {layer}");
            }

            clothing.TryToggleFold((uniform, foldable), hood, human);
            Assert.That(foldable.ActivatedPrefix, Is.Null);
            foreach (var layer in HeadLayers)
            {
                Assert.That(hidden.ContainsKey(layer), $"raising the hood should cover the wearer's {layer} again");
            }

            Assert.That(entMan.HasComponent<Content.Shared._RMC14.Clothing.RMCUnstrippableComponent>(uniform));
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task JoeLetsGoOfDeadBodies()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await LayFloor(server, map);

        EntityUid joe = default;
        EntityUid human = default;
        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            joe = entMan.SpawnEntity("CMUMobWorkingJoeHostile", map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            human = entMan.SpawnEntity("CMMobHuman", map.GridCoords.Offset(new Vector2(1.5f, 0.5f)));
            // A pull from outside the Joe's own grab is probed with a light attack the disarm roll could swap.
            entMan.GetComponent<CMUHostileWorkingJoeComponent>(joe).DisarmChance = 0f;
            Assert.That(entMan.System<PullingSystem>().TryStartPull(joe, human), "Joe should be able to grab the human");
        });

        await pair.RunTicksSync(5);
        await server.WaitAssertion(() =>
        {
            Assert.That(server.EntMan.GetComponent<PullerComponent>(joe).Pulling, Is.EqualTo(human), "a living victim stays held");
            server.System<MobStateSystem>().ChangeMobState(human, MobState.Dead);
        });

        await pair.RunTicksSync(5);
        await server.WaitAssertion(() =>
            Assert.That(server.EntMan.GetComponent<PullerComponent>(joe).Pulling, Is.Null, "Joe should drop a dead body"));

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task JoeCanTightenAPullIntoAnAggressiveGrip()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await LayFloor(server, map);

        EntityUid joe = default;
        EntityUid human = default;
        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            joe = entMan.SpawnEntity("CMUMobWorkingJoeHostile", map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            human = entMan.SpawnEntity("CMMobHuman", map.GridCoords.Offset(new Vector2(1.5f, 0.5f)));
            entMan.RemoveComponent<HTNComponent>(joe);

            var comp = entMan.GetComponent<CMUHostileWorkingJoeComponent>(joe);
            comp.AggressiveGripChance = 1f;
            comp.AggressiveGripDelay = TimeSpan.Zero;
            comp.DisarmChance = 0f;
            Assert.That(entMan.System<PullingSystem>().TryStartPull(joe, human));
        });

        await pair.RunTicksSync(5);
        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var melee = entMan.System<SharedMeleeWeaponSystem>();
            Assert.That(melee.TryGetWeapon(joe, out var weaponUid, out var weapon));
            entMan.System<Content.Shared.CombatMode.SharedCombatModeSystem>().SetInCombatMode(joe, true);
            Assert.That(melee.AttemptLightAttack(joe, weaponUid, weapon, human), "Joe should be able to punch the human");
        });

        await pair.RunTicksSync(5);
        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            Assert.That(entMan.GetComponent<PullerComponent>(joe).Pulling, Is.EqualTo(human));
            Assert.That(entMan.GetComponent<CanFiremanCarryComponent>(joe).AggressiveGrab, "a punch on a held victim should be able to tighten into an aggressive grip");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task JoeAlwaysDisarmingDealsNoPunchDamage()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await LayFloor(server, map);

        EntityUid joe = default;
        EntityUid human = default;
        TimeSpan firstAttack = default;
        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            // Exactly one tile is the Joe's melee planning boundary. It should swing without wandering first.
            joe = entMan.SpawnEntity("CMUMobWorkingJoeHostile", map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            human = entMan.SpawnEntity("CMMobHuman", map.GridCoords.Offset(new Vector2(1.5f, 0.5f)));
            entMan.System<SharedTransformSystem>().AnchorEntity(human);
            var comp = entMan.GetComponent<CMUHostileWorkingJoeComponent>(joe);
            comp.DisarmChance = 1f;
            comp.GrabChance = 0f;
            entMan.System<SharedMeleeWeaponSystem>().TryGetWeapon(joe, out _, out var weapon);
            firstAttack = weapon.NextAttack;
        });

        await pair.RunTicksSync(300);
        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            entMan.System<SharedMeleeWeaponSystem>().TryGetWeapon(joe, out _, out var weapon);
            Assert.That(weapon.NextAttack, Is.GreaterThan(firstAttack), "Joe should have swung at the human");
            Assert.That(entMan.System<DamageableSystem>().GetTotalDamage(human).Float(), Is.EqualTo(0f),
                "with a 100% disarm chance every swing should be a disarm, not a punch");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task JoeRegistersSynthetics()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await LayFloor(server, map);

        EntityUid joe = default;
        EntityUid synth = default;
        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            joe = entMan.SpawnEntity("CMUMobWorkingJoeHostile", map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            entMan.SpawnEntity("CMUMobWorkingJoeHostile", map.GridCoords.Offset(new Vector2(-2.5f, 0.5f)));
            Assert.That(entMan.GetComponent<CMUHostileWorkingJoeComponent>(joe).SynthLines, Does.Contain(new ProtoId<Content.Shared.Chat.Prototypes.EmotePrototype>("WorkingJoeSynthRegistered")));
        });

        await pair.RunTicksSync(90);
        await server.WaitAssertion(() =>
        {
            var comp = server.EntMan.GetComponent<CMUHostileWorkingJoeComponent>(joe);
            Assert.That(comp.KnownSynths, Is.Empty, "fellow hostile Joes shouldn't be registered");
            synth = server.EntMan.SpawnEntity("CMUMobWorkingJoeSurvivor", map.GridCoords.Offset(new Vector2(3.5f, 0.5f)));
        });

        await pair.RunTicksSync(90);
        await server.WaitAssertion(() =>
        {
            var comp = server.EntMan.GetComponent<CMUHostileWorkingJoeComponent>(joe);
            Assert.That(comp.KnownSynths.ContainsKey(synth), "Joe should notice the synthetic");
            Assert.That(comp.NextSynth, Is.GreaterThan(TimeSpan.Zero), "Joe should say its synthetic registered line");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task RareJoeSpawnsHoldingTheAdminJack()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        EntityUid joe = default;
        await server.WaitPost(() => joe = server.EntMan.SpawnEntity("CMUTestJoeAlwaysJacked", map.GridCoords));
        await pair.RunTicksSync(3);

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var held = entMan.System<Content.Shared.Hands.EntitySystems.SharedHandsSystem>().EnumerateHeld(joe).ToList();
            Assert.That(held.Select(h => entMan.GetComponent<MetaDataComponent>(h).EntityPrototype?.ID),
                Does.Contain("AU14MaintenanceJackSpecialAdmin"), "the rare Joe should spawn holding the admin jack");

            var tool = entMan.System<NPCSteeringSystem>().FindPryingTool(joe);
            Assert.That(tool, Is.Not.Null);
            Assert.That(entMan.GetComponent<MetaDataComponent>(tool!.Value).EntityPrototype?.ID,
                Is.EqualTo("AU14MaintenanceJackSpecialAdmin"), "the held jack should be the tool it pries with");

            var proto = server.ProtoMan.Index<EntityPrototype>("CMUMobWorkingJoeHostile");
            var comp = (CMUHostileWorkingJoeComponent) proto.Components["CMUHostileWorkingJoe"].Component;
            Assert.That(comp.RareWeapon?.Id, Is.EqualTo("AU14MaintenanceJackSpecialAdmin"));
            Assert.That(comp.RareWeaponChance, Is.GreaterThan(0f).And.LessThanOrEqualTo(0.1f), "the jack should be rare");
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>
    ///     A walled corridor with a powered door between the Joe and a human. A public door opens to the Joe's
    ///     colonist access; an engineering-only one refuses it, and the Joe must back off instead of freezing there.
    /// </summary>
    [TestCase("CMUTestJoePoweredPublicDoor", true)]
    [TestCase("CMUTestJoePoweredEngineeringDoor", false)]
    [TestCase("CMUFenceSlimBlueDoor", true)] // no access reader, opens on a click: the Joe used to path around it
    public async Task JoeHandlesPoweredDoors(string doorProto, bool opens)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        await server.WaitPost(() =>
        {
            var maps = server.System<SharedMapSystem>();
            for (var x = -8; x <= 8; x++)
            {
                for (var y = -1; y <= 1; y++)
                    maps.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);
            }
        });

        EntityUid joe = default;
        EntityUid door = default;
        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            for (var x = -8; x <= 8; x++)
            {
                entMan.SpawnEntity("CMWallMetal", map.GridCoords.Offset(new Vector2(x + 0.5f, -0.5f)));
                entMan.SpawnEntity("CMWallMetal", map.GridCoords.Offset(new Vector2(x + 0.5f, 1.5f)));
            }

            door = entMan.SpawnEntity(doorProto, map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            joe = entMan.SpawnEntity("CMUMobWorkingJoeHostile", map.GridCoords.Offset(new Vector2(-5.5f, 0.5f)));
            var human = entMan.SpawnEntity("CMMobHuman", map.GridCoords.Offset(new Vector2(5.5f, 0.5f)));
            entMan.System<SharedTransformSystem>().AnchorEntity(human);
            // Start an active chase. A closed fence blocks sight, and the human starts outside idle vision.
            entMan.System<NpcFactionSystem>().AggroEntity(joe, human);
            entMan.GetComponent<HTNComponent>(joe).Blackboard.SetValue("Target", human);
            // This case exercises ordinary colonist access. The rare admin jack can force powered doors.
            entMan.GetComponent<CMUHostileWorkingJoeComponent>(joe).PendingWeapon = null;
        });

        var opened = false;
        var backedOff = false;
        for (var i = 0; i < 40 && !opened && !backedOff; i++)
        {
            await pair.RunTicksSync(15);
            await server.WaitPost(() =>
            {
                var entMan = server.EntMan;
                opened = entMan.GetComponent<DoorComponent>(door).State is DoorState.Open or DoorState.Opening;
                backedOff = entMan.GetComponent<CMUHostileWorkingJoeComponent>(joe).DoorBackoffUntil > server.Timing.CurTime;
            });
        }

        await server.WaitAssertion(() =>
        {
            if (opens)
            {
                Assert.That(opened, "Joe's colonist access should open a public powered door");
                return;
            }

            Assert.That(opened, Is.False, "an engineering-only powered door must stay shut for the Joe");
            Assert.That(backedOff, "Joe should back off from a door that refuses it");
            var htn = server.EntMan.GetComponent<HTNComponent>(joe);
            Assert.That(htn.Blackboard.TryGetValue<bool>(Content.Server.NPC.NPCBlackboard.NavPry, out var pry, server.EntMan) && pry, Is.False,
                "while backing off the Joe shouldn't route through doors");
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>
    ///     Regression: a Joe chasing someone it can see through a Charon's Crucible double door (one entity, two tiles,
    ///     rotated like the map's) kept re-planning, stepping between the two halves and dropping its pry, and never got
    ///     through. The human wanders between the two halves to keep the Joe's target moving.
    /// </summary>
    [TestCase("CMUDoubleDoorCharonsCrucibleGlassTeal")] // unpowered on the test map: needs the crowbar
    [TestCase("CMUTestJoePoweredPublicDoubleDoor")] // powered, colonist access: just opens
    public async Task JoeGetsThroughDoubleDoorToAMovingTarget(string doorProto)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        // A two-wide corridor running north, walled in, closed by the double door across both tiles at y = 0.
        await server.WaitPost(() =>
        {
            var maps = server.System<SharedMapSystem>();
            for (var y = -8; y <= 8; y++)
            {
                for (var x = -2; x <= 1; x++)
                    maps.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);
            }
        });

        EntityUid joe = default;
        EntityUid human = default;
        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            for (var y = -8; y <= 8; y++)
            {
                entMan.SpawnEntity("CMWallMetal", map.GridCoords.Offset(new Vector2(-1.5f, y + 0.5f)));
                entMan.SpawnEntity("CMWallMetal", map.GridCoords.Offset(new Vector2(1.5f, y + 0.5f)));
            }

            var door = entMan.SpawnEntity(doorProto, map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            entMan.System<SharedTransformSystem>().SetLocalRotation(door, Angle.FromDegrees(90));
            entMan.System<SharedTransformSystem>().AnchorEntity(door);

            // Start on opposite sides of the door and within the Joe's sight range.
            joe = entMan.SpawnEntity("CMUMobWorkingJoeHostile", map.GridCoords.Offset(new Vector2(0.5f, -2.5f)));
            human = entMan.SpawnEntity("CMMobHuman", map.GridCoords.Offset(new Vector2(-0.5f, 4.5f)));
        });

        var through = false;
        for (var i = 0; i < 60 && !through; i++)
        {
            await pair.RunTicksSync(15);
            var step = i;
            await server.WaitPost(() =>
            {
                var xforms = server.System<SharedTransformSystem>();
                // keep out of reach, but switch sides of the corridor so the Joe keeps re-targeting
                xforms.SetCoordinates(human, map.GridCoords.Offset(new Vector2(step % 4 < 2 ? -0.5f : 0.5f, 5.5f)));
                through = xforms.GetWorldPosition(joe).Y > 1.5f;
            });
        }

        await server.WaitAssertion(() => Assert.That(through, $"Joe should get through the {doorProto} to the human beyond it"));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task JoeDoesNotFallAsleepWithoutAPlayer()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await LayFloor(server, map);

        EntityUid joe = default;
        await server.WaitPost(() => joe = server.EntMan.SpawnEntity("CMUMobWorkingJoeHostile", map.GridCoords));
        await pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            Assert.That(server.EntMan.HasComponent<Content.Shared.SSDIndicator.SSDIndicatorComponent>(joe), Is.False,
                "playerless hostile Joes must not be put to SSD sleep (ic.ssd_sleep_time), or they collapse for good");
            Assert.That(server.System<Content.Shared.Standing.StandingStateSystem>().IsDown(joe), Is.False);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task LasalleJoesCarryAPackOfColonyLoot()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var inventory = entMan.System<InventorySystem>();
            var storage = entMan.System<Content.Shared.Storage.EntitySystems.SharedStorageSystem>();
            var contents = new HashSet<string>();
            for (var i = 0; i < 6; i++)
            {
                var joe = entMan.SpawnEntity("CMUMobWorkingJoeHostileLasalle", map.GridCoords);
                Assert.That(inventory.TryGetSlotEntity(joe, "back", out var pack), "Lasalle Joe should wear a backpack");
                Assert.That(entMan.GetComponent<MetaDataComponent>(pack!.Value).EntityPrototype?.ID, Is.EqualTo("CMUBackpackWorkingJoeLasalleLoot"));

                var items = entMan.GetComponent<Content.Shared.Storage.StorageComponent>(pack.Value).Container.ContainedEntities;
                var loot = items.Count(e => entMan.GetComponent<MetaDataComponent>(e).EntityPrototype?.ID != "CMFireExtinguisherPortable");
                Assert.That(loot, Is.InRange(1, 6), "the pack should hold a few pieces of loot");
                foreach (var item in items)
                    contents.Add(entMan.GetComponent<MetaDataComponent>(item).EntityPrototype?.ID ?? "");
            }

            Assert.That(contents.Count, Is.GreaterThan(4), "loot should vary between Joes");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task JoeGrabIsNotCancelledByTheDisarmRoll()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await LayFloor(server, map);

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var melee = entMan.System<SharedMeleeWeaponSystem>();
            var joe = entMan.SpawnEntity("CMUMobWorkingJoeHostile", map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            var human = entMan.SpawnEntity("CMMobHuman", map.GridCoords.Offset(new Vector2(1.5f, 0.5f)));
            entMan.RemoveComponent<HTNComponent>(joe);

            var comp = entMan.GetComponent<CMUHostileWorkingJoeComponent>(joe);
            comp.DisarmChance = 1f;
            comp.GrabChance = 1f;
            comp.NextGrab = TimeSpan.Zero;

            // A 100% disarm chance would turn a real punch into a disarm, so raise the landed hit directly.
            Assert.That(melee.TryGetWeapon(joe, out var weaponUid, out _));
            var ev = new Content.Shared.Weapons.Melee.Events.MeleeHitEvent(new List<EntityUid> { human }, joe, weaponUid, new Content.Shared.Damage.DamageSpecifier(), null);
            entMan.EventBus.RaiseLocalEvent(joe, ev);

            Assert.That(entMan.GetComponent<PullerComponent>(joe).Pulling, Is.EqualTo(human),
                "with a 100% disarm chance the Joe's own grab must still go through");
        });

        await pair.CleanReturnAsync();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task JoePatsOutItsOwnFireOnlyWithNoPreyInSight(bool preyInSight)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await LayFloor(server, map);

        EntityUid joe = default;
        await server.WaitAssertion(() =>
        {
            joe = server.EntMan.SpawnEntity("CMUMobWorkingJoeHostile", map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            if (preyInSight)
                server.EntMan.SpawnEntity("CMMobHuman", map.GridCoords.Offset(new Vector2(4.5f, 0.5f)));
        });

        await pair.RunTicksSync(30);
        await server.WaitAssertion(() =>
        {
            var flammable = server.System<SharedRMCFlammableSystem>();
            flammable.Ignite(joe, 30, 30, null);
            Assert.That(flammable.IsOnFire(joe), "the test Joe should catch fire");
        });

        await pair.RunTicksSync(120);
        await server.WaitAssertion(() =>
        {
            var comp = server.EntMan.GetComponent<CMUHostileWorkingJoeComponent>(joe);
            if (preyInSight)
                Assert.That(comp.NextPat, Is.EqualTo(TimeSpan.Zero), "a Joe with its prey in sight keeps chasing instead of patting");
            else
                Assert.That(comp.NextPat, Is.GreaterThan(TimeSpan.Zero), "a Joe with nobody to chase pats out its own fire");
        });

        await pair.CleanReturnAsync();
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task IdleJoePatsOutABurningJoeOnlyIfDead(bool dead)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await LayFloor(server, map);

        EntityUid patter = default;
        EntityUid burning = default;
        await server.WaitAssertion(() =>
        {
            patter = server.EntMan.SpawnEntity("CMUMobWorkingJoeHostile", map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            burning = server.EntMan.SpawnEntity("CMUMobWorkingJoeHostile", map.GridCoords.Offset(new Vector2(3.5f, 0.5f)));
            server.System<SharedTransformSystem>().AnchorEntity(burning);
            if (dead)
            {
                var blunt = server.ProtoMan.Index<Content.Shared.Damage.Prototypes.DamageTypePrototype>("Blunt");
                server.System<DamageableSystem>().TryChangeDamage(burning, new Content.Shared.Damage.DamageSpecifier(blunt, 310), true);
                Assert.That(server.System<MobStateSystem>().IsDead(burning), "the burning Joe should be dead");
            }
        });

        await pair.RunTicksSync(30);
        await server.WaitAssertion(() =>
        {
            var flammable = server.System<SharedRMCFlammableSystem>();
            flammable.Ignite(burning, 30, 30, null);
            Assert.That(flammable.IsOnFire(burning), "the test Joe should catch fire");
        });

        var patted = false;
        for (var i = 0; i < 20 && !patted; i++)
        {
            await pair.RunTicksSync(15);
            await server.WaitPost(() =>
            {
                // A living Joe pats itself out within a second, so keep it burning and in place for the test.
                var flammable = server.System<SharedRMCFlammableSystem>();
                if (!flammable.IsOnFire(burning))
                    flammable.Ignite(burning, 30, 30, null);
                patted = server.EntMan.GetComponent<CMUHostileWorkingJoeComponent>(patter).NextPat > TimeSpan.Zero;
            });
        }

        await server.WaitAssertion(() =>
        {
            if (dead)
                Assert.That(patted, "a Joe with nobody to chase walks over and pats out a dead colleague's fire");
            else
                Assert.That(patted, Is.False, "a living burning Joe pats out its own fire");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task IdleJoeWeldsADamagedJoe()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await LayFloor(server, map);

        EntityUid patient = default;
        await server.WaitAssertion(() =>
        {
            server.EntMan.SpawnEntity("CMUMobWorkingJoeHostile", map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            patient = server.EntMan.SpawnEntity("CMUMobWorkingJoeHostile", map.GridCoords.Offset(new Vector2(3.5f, 0.5f)));
            var blunt = server.ProtoMan.Index<Content.Shared.Damage.Prototypes.DamageTypePrototype>("Blunt");
            server.System<DamageableSystem>().TryChangeDamage(patient, new Content.Shared.Damage.DamageSpecifier(blunt, 40), true);
        });

        var repaired = false;
        for (var i = 0; i < 40 && !repaired; i++)
        {
            await pair.RunTicksSync(30);
            await server.WaitPost(() =>
            {
                repaired = server.System<DamageableSystem>().GetDamagePerGroup(patient)["Brute"] < 40;
            });
        }

        await server.WaitAssertion(() => Assert.That(repaired, "an idle Joe should weld its damaged colleague"));
        await pair.CleanReturnAsync();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task JoeKeepsOffLavaUnlessChasing(bool chasing)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        // A three-tile corridor running east, cut across by lava from x = -1 to 1.
        await server.WaitPost(() =>
        {
            var maps = server.System<SharedMapSystem>();
            var lava = new Tile(server.ResolveDependency<Robust.Shared.Map.ITileDefinitionManager>()["CMUFloorCharonsCrucibleHotLava"].TileId);
            for (var x = -8; x <= 8; x++)
            {
                for (var y = -2; y <= 2; y++)
                    maps.SetTile(map.Grid, new Vector2i(x, y), x is >= -1 and <= 1 && y is >= -1 and <= 1 ? lava : map.Tile.Tile);
            }
        });

        EntityUid joe = default;
        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            for (var x = -8; x <= 8; x++)
            {
                entMan.SpawnEntity("CMWallMetal", map.GridCoords.Offset(new Vector2(x + 0.5f, -1.5f)));
                entMan.SpawnEntity("CMWallMetal", map.GridCoords.Offset(new Vector2(x + 0.5f, 2.5f)));
            }

            joe = entMan.SpawnEntity("CMUMobWorkingJoeHostile", map.GridCoords.Offset(new Vector2(-4.5f, 0.5f)));
            if (chasing)
                entMan.SpawnEntity("CMMobHuman", map.GridCoords.Offset(new Vector2(3.5f, 0.5f)));
        });

        var crossed = false;
        var waded = false;
        for (var i = 0; i < 30 && !crossed; i++)
        {
            await pair.RunTicksSync(30);
            await server.WaitPost(() =>
            {
                if (!chasing)
                {
                    // Keep sending it east, the way a search for a last-seen human would.
                    server.EntMan.GetComponent<HTNComponent>(joe).Blackboard.SetValue(
                        CMUHostileWorkingJoeSystem.SearchKey, map.GridCoords.Offset(new Vector2(4.5f, 0.5f)));
                }

                waded |= server.EntMan.HasComponent<Content.Shared.CMU14.CharonsCrucible.CMUInLavaComponent>(joe);
                crossed = server.System<SharedTransformSystem>().GetWorldPosition(joe).X > 1.5f;
            });
        }

        await server.WaitAssertion(() =>
        {
            if (chasing)
            {
                Assert.That(crossed, "a Joe chasing a human wades through the lava after them");
            }
            else
            {
                Assert.That(waded, Is.False, "an idle Joe never steps into lava");
                Assert.That(crossed, Is.False);
            }
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task IdleJoeCablesABurnedJoe()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await LayFloor(server, map);

        EntityUid repairer = default;
        EntityUid patient = default;
        await server.WaitAssertion(() =>
        {
            // Lasalle Joes carry a filled tool belt, thin LV cable included.
            repairer = server.EntMan.SpawnEntity("CMUMobWorkingJoeHostileLasalle", map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            patient = server.EntMan.SpawnEntity("CMUMobWorkingJoeHostile", map.GridCoords.Offset(new Vector2(3.5f, 0.5f)));
            var heat = server.ProtoMan.Index<Content.Shared.Damage.Prototypes.DamageTypePrototype>("Heat");
            server.System<DamageableSystem>().TryChangeDamage(patient, new Content.Shared.Damage.DamageSpecifier(heat, 40), true);
        });

        var repaired = false;
        var heldCable = false;
        for (var i = 0; i < 40 && !repaired; i++)
        {
            await pair.RunTicksSync(30);
            await server.WaitPost(() =>
            {
                var comp = server.EntMan.GetComponent<CMUHostileWorkingJoeComponent>(repairer);
                heldCable |= comp.DrawnTool is { } tool &&
                             server.EntMan.HasComponent<Content.Shared._RMC14.Repairable.RMCCableCoilComponent>(tool) &&
                             server.System<SharedHandsSystem>().IsHolding(repairer, tool);
                repaired = server.System<DamageableSystem>().GetDamagePerGroup(patient)["Burn"] < 40;
            });
        }

        await server.WaitAssertion(() =>
        {
            Assert.That(repaired, "an idle Joe with cable should repair its burned colleague");
            Assert.That(heldCable, "the Joe takes the cable out of its belt into a hand to use it");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task JoePutsAwayASpentBlowtorch()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await LayFloor(server, map);

        EntityUid repairer = default;
        EntityUid patient = default;
        await server.WaitAssertion(() =>
        {
            repairer = server.EntMan.SpawnEntity("CMUMobWorkingJoeHostile", map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            patient = server.EntMan.SpawnEntity("CMUMobWorkingJoeHostile", map.GridCoords.Offset(new Vector2(3.5f, 0.5f)));
            var blunt = server.ProtoMan.Index<Content.Shared.Damage.Prototypes.DamageTypePrototype>("Blunt");
            server.System<DamageableSystem>().TryChangeDamage(patient, new Content.Shared.Damage.DamageSpecifier(blunt, 100), true);
        });

        // Wait for the Joe to take its welder out of the pouch.
        EntityUid? welder = null;
        for (var i = 0; i < 20 && welder == null; i++)
        {
            await pair.RunTicksSync(30);
            await server.WaitPost(() =>
            {
                if (server.EntMan.GetComponent<CMUHostileWorkingJoeComponent>(repairer).DrawnTool is { } tool &&
                    server.EntMan.HasComponent<Content.Shared._RMC14.Repairable.BlowtorchComponent>(tool) &&
                    server.System<SharedHandsSystem>().IsHolding(repairer, tool))
                {
                    welder = tool;
                }
            });
        }

        Content.Shared.FixedPoint.FixedPoint2 brute = default;
        await server.WaitAssertion(() =>
        {
            Assert.That(welder, Is.Not.Null, "the Joe should draw its welder into a hand to weld");
            var solutions = server.System<Content.Shared.Chemistry.EntitySystems.SharedSolutionContainerSystem>();
            var name = server.EntMan.GetComponent<Content.Shared.Tools.Components.WelderComponent>(welder!.Value).FuelSolutionName;
            Assert.That(solutions.TryGetSolution(welder.Value, name, out var fuel), Is.True);
            solutions.RemoveAllSolution(fuel!.Value);
            brute = server.System<DamageableSystem>().GetDamagePerGroup(patient)["Brute"];
        });

        await pair.RunTicksSync(150);
        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            Assert.That(server.System<SharedHandsSystem>().IsHolding(repairer, welder), Is.False,
                "a spent blowtorch goes back where it came from");
            Assert.That(server.System<Robust.Shared.Containers.SharedContainerSystem>().TryGetContainingContainer(welder!.Value, out var container), Is.True);
            Assert.That(server.System<InventorySystem>().TryGetSlotEntity(repairer, "pocket1", out var pouch), Is.True);
            Assert.That(container!.Owner, Is.EqualTo(pouch), "the welder came out of the tools pouch and goes back in it");
            Assert.That(entMan.System<Content.Shared.Item.ItemToggle.ItemToggleSystem>().IsActivated(welder.Value), Is.False);
            Assert.That(server.System<DamageableSystem>().GetDamagePerGroup(patient)["Brute"], Is.GreaterThanOrEqualTo(brute),
                "no more welding with an empty blowtorch");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task JoeRebootsADeadJoeOnceRepairedAQuarter()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await LayFloor(server, map);

        EntityUid repairer = default;
        EntityUid patient = default;
        await server.WaitAssertion(() =>
        {
            repairer = server.EntMan.SpawnEntity("CMUTestJoeAlwaysKeyed", map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            patient = server.EntMan.SpawnEntity("CMUMobWorkingJoeHostile", map.GridCoords.Offset(new Vector2(2.5f, 0.5f)));
            var blunt = server.ProtoMan.Index<Content.Shared.Damage.Prototypes.DamageTypePrototype>("Blunt");
            server.System<DamageableSystem>().TryChangeDamage(patient, new Content.Shared.Damage.DamageSpecifier(blunt, 310), true);
            Assert.That(server.System<MobStateSystem>().IsDead(patient), "the patient should be dead");
        });

        var revived = false;
        var maxDamageAtReboot = Content.Shared.FixedPoint.FixedPoint2.Zero;
        for (var i = 0; i < 120 && !revived; i++)
        {
            await pair.RunTicksSync(30);
            await server.WaitPost(() =>
            {
                revived = !server.System<MobStateSystem>().IsDead(patient);
                if (revived)
                    maxDamageAtReboot = server.System<DamageableSystem>().GetTotalDamage(patient);
            });
        }

        await server.WaitAssertion(() =>
        {
            Assert.That(server.System<InventorySystem>().TryGetSlotEntity(repairer, "pocket2", out var key) ||
                        revived, "the keyed Joe should carry its reset key in the free pocket");
            Assert.That(revived, "a Joe with a reset key should repair a dead Joe and boot it back up");
            Assert.That(maxDamageAtReboot.Float(), Is.LessThanOrEqualTo(300 * 0.75f + 1f),
                "it is only booted once repaired at least a quarter of the way");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task JoeSaysALineOverItsKill()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await LayFloor(server, map);

        EntityUid joe = default;
        await server.WaitAssertion(() =>
        {
            joe = server.EntMan.SpawnEntity("CMUMobWorkingJoeHostile", map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            var human = server.EntMan.SpawnEntity("CMMobHuman", map.GridCoords.Offset(new Vector2(1.5f, 0.5f)));
            var blunt = server.ProtoMan.Index<Content.Shared.Damage.Prototypes.DamageTypePrototype>("Blunt");
            server.System<DamageableSystem>().TryChangeDamage(human, new Content.Shared.Damage.DamageSpecifier(blunt, 1000), true,
                origin: joe);
            Assert.That(server.System<MobStateSystem>().IsDead(human), "the human should be dead");
            Assert.That(server.EntMan.GetComponent<CMUHostileWorkingJoeComponent>(joe).NextKill,
                Is.GreaterThan(server.Timing.CurTime), "the Joe should have said a kill line");
        });

        await pair.CleanReturnAsync();
    }

    private static async Task LayFloor(RobustIntegrationTest.ServerIntegrationInstance server, TestMapData map)
    {
        await server.WaitPost(() =>
        {
            var maps = server.System<SharedMapSystem>();
            for (var x = -10; x <= 10; x++)
            {
                for (var y = -10; y <= 10; y++)
                    maps.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);
            }
        });
    }
}
