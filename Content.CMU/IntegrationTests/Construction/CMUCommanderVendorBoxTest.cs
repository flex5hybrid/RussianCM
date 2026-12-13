using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.GameTicking;
using Content.Server.GameTicking.Presets;
using Content.Shared._RMC14.Marines;
using Content.Shared._RMC14.Overwatch;
using Content.Shared._RMC14.Vendors;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Storage;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.CMU14.Construction;

public sealed class CMUCommanderVendorBoxTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false };

    [TestCase("DistressSignal", "CMUBattalionCommanderCombatVendorDistressFOF", "govfor", "RMCOverwatchConsoleGovfor")]
    [TestCase("ForceOnForce", "CMUBattalionCommanderCombatVendorDistressFOF", "opfor", "RMCOverwatchConsoleOpfor")]
    [TestCase("Insurgency", "CMUBattalionCommanderCombatVendorInsurgency", "govfor", "RMCOverwatchConsoleGovfor")]
    public async Task KitBoxDeploysEachStructureSeparately(string preset, string combatVendor, string faction, string overwatchConsole)
    {
        var map = await Pair.CreateTestMap();
        EntityUid user = default;
        EntityUid combatDeployer = default;
        EntityUid overwatchDeployer = default;
        var clothingTile = map.GridCoords.Offset(new Vector2(1.5f, 0.5f));
        var combatTile = map.GridCoords.Offset(new Vector2(-0.5f, 0.5f));
        var emptyTile = map.GridCoords.Offset(new Vector2(0.5f, 1.5f));
        var overwatchTile = map.GridCoords.Offset(new Vector2(0.5f, -0.5f));
        var ticker = Server.System<GameTicker>();
        var currentPreset = typeof(GameTicker).GetProperty(nameof(GameTicker.CurrentPreset))!;
        GamePresetPrototype? previous = null;

        try
        {
            await Server.WaitAssertion(() =>
            {
                previous = ticker.CurrentPreset;
                currentPreset.SetValue(ticker, SProtoMan.Index<GamePresetPrototype>(preset));
                var maps = Server.System<SharedMapSystem>();
                maps.SetTile(map.Grid, new Vector2i(-1, 0), map.Tile.Tile);
                maps.SetTile(map.Grid, new Vector2i(1, 0), map.Tile.Tile);
                maps.SetTile(map.Grid, new Vector2i(0, -1), map.Tile.Tile);

                var position = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
                user = SEntMan.SpawnAttachedTo("CMMobHuman", position);
                SEntMan.EnsureComponent<MarineComponent>(user).Faction = faction;
                var kit = SEntMan.SpawnAttachedTo("CMUKitPlatoonCommander", position);
                var contents = SComp<StorageComponent>(kit).Container.ContainedEntities;
                Assert.That(contents, Has.Count.EqualTo(8));
                var box = contents.Single(item => PrototypeId(item) == "CMUCommanderVendorBox");
                var deployers = SComp<StorageComponent>(box).Container.ContainedEntities;
                Assert.That(deployers, Has.Count.EqualTo(3));
                var clothingDeployer = deployers.Single(item => PrototypeId(item) == "CMUCommanderClothingVendorDeployer");
                combatDeployer = deployers.Single(item => PrototypeId(item) == "CMUCommanderCombatVendorDeployer");
                overwatchDeployer = deployers.Single(item => PrototypeId(item) == "CMUCommanderOverwatchConsoleDeployer");

                SEntMan.SpawnAttachedTo("CMCrowbar", clothingTile);
                Assert.That(Server.System<SharedHandsSystem>().TryPickup(user, clothingDeployer), Is.True);
                Place(user, clothingDeployer, emptyTile);
                Assert.That(SEntMan.IsQueuedForDeletion(clothingDeployer), Is.False);
                Assert.That(RacksOnGrid(map.Grid.Owner), Is.Empty);
                Place(user, clothingDeployer, clothingTile);
                Assert.That(SEntMan.IsQueuedForDeletion(clothingDeployer), Is.True);
                Assert.That(RacksOnGrid(map.Grid.Owner), Is.EquivalentTo(new[] { "CMUBattalionCommanderVendor" }));
                Assert.That(deployers, Does.Contain(combatDeployer));
                Assert.That(deployers, Does.Contain(overwatchDeployer));
            });

            await RunTicksSync(1);
            await Server.WaitAssertion(() =>
            {
                Assert.That(Server.System<SharedHandsSystem>().TryPickup(user, combatDeployer), Is.True);
                Place(user, combatDeployer, clothingTile);
                Assert.That(SEntMan.IsQueuedForDeletion(combatDeployer), Is.False);
                Place(user, combatDeployer, combatTile);
                Assert.That(SEntMan.IsQueuedForDeletion(combatDeployer), Is.True);
                Assert.That(RacksOnGrid(map.Grid.Owner), Is.EquivalentTo(new[] { "CMUBattalionCommanderVendor", combatVendor }));
            });

            await RunTicksSync(1);
            await Server.WaitAssertion(() =>
            {
                Assert.That(Server.System<SharedHandsSystem>().TryPickup(user, overwatchDeployer), Is.True);
                Place(user, overwatchDeployer, clothingTile);
                Assert.That(SEntMan.IsQueuedForDeletion(overwatchDeployer), Is.False);
                Place(user, overwatchDeployer, overwatchTile);
                Assert.That(SEntMan.IsQueuedForDeletion(overwatchDeployer), Is.True);

                var console = SEntMan.EntityQuery<OverwatchConsoleComponent, TransformComponent>()
                    .Single(entry => entry.Item2.GridUid == map.Grid.Owner).Item2;
                Assert.That(PrototypeId(console.Owner), Is.EqualTo(overwatchConsole));
                Assert.That(console.Anchored, Is.True);
            });
        }
        finally
        {
            await Server.WaitPost(() => currentPreset.SetValue(ticker, previous));
        }
    }

    private string? PrototypeId(EntityUid item) => SComp<MetaDataComponent>(item).EntityPrototype?.ID;

    private void Place(EntityUid user, EntityUid deployer, EntityCoordinates coordinates)
    {
        SEntMan.EventBus.RaiseLocalEvent(deployer, new AfterInteractEvent(user, deployer, null, coordinates, true));
    }

    private string?[] RacksOnGrid(EntityUid grid)
    {
        var racks = SEntMan.EntityQuery<CMAutomatedVendorComponent, TransformComponent>()
            .Select(entry => entry.Item2)
            .Where(transform => transform.GridUid == grid)
            .ToArray();
        Assert.That(racks.All(transform => transform.Anchored), Is.True);
        return racks.Select(transform => PrototypeId(transform.Owner)).ToArray();
    }
}
