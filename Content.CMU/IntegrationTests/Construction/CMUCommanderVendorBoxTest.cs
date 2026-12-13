using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.GameTicking;
using Content.Server.GameTicking.Presets;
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

    [TestCase("DistressSignal", "CMUBattalionCommanderCombatVendorDistressFOF")]
    [TestCase("ForceOnForce", "CMUBattalionCommanderCombatVendorDistressFOF")]
    [TestCase("Insurgency", "CMUBattalionCommanderCombatVendorInsurgency")]
    public async Task KitBoxDeploysEachRackSeparately(string preset, string combatVendor)
    {
        var map = await Pair.CreateTestMap();
        EntityUid user = default;
        EntityUid combatDeployer = default;
        var clothingTile = map.GridCoords.Offset(new Vector2(1.5f, 0.5f));
        var combatTile = map.GridCoords.Offset(new Vector2(-0.5f, 0.5f));
        var emptyTile = map.GridCoords.Offset(new Vector2(0.5f, 1.5f));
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

                var position = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
                user = SEntMan.SpawnAttachedTo("CMMobHuman", position);
                var kit = SEntMan.SpawnAttachedTo("CMUKitPlatoonCommander", position);
                var contents = SComp<StorageComponent>(kit).Container.ContainedEntities;
                Assert.That(contents, Has.Count.EqualTo(8));
                var box = contents.Single(item => PrototypeId(item) == "CMUCommanderVendorBox");
                var deployers = SComp<StorageComponent>(box).Container.ContainedEntities;
                Assert.That(deployers, Has.Count.EqualTo(2));
                var clothingDeployer = deployers.Single(item => PrototypeId(item) == "CMUCommanderClothingVendorDeployer");
                combatDeployer = deployers.Single(item => PrototypeId(item) == "CMUCommanderCombatVendorDeployer");

                SEntMan.SpawnAttachedTo("CMCrowbar", clothingTile);
                Assert.That(Server.System<SharedHandsSystem>().TryPickup(user, clothingDeployer), Is.True);
                Place(user, clothingDeployer, emptyTile);
                Assert.That(SEntMan.IsQueuedForDeletion(clothingDeployer), Is.False);
                Assert.That(RacksOnGrid(map.Grid.Owner), Is.Empty);
                Place(user, clothingDeployer, clothingTile);
                Assert.That(SEntMan.IsQueuedForDeletion(clothingDeployer), Is.True);
                Assert.That(RacksOnGrid(map.Grid.Owner), Is.EquivalentTo(new[] { "CMUBattalionCommanderVendor" }));
                Assert.That(deployers, Does.Contain(combatDeployer));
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
