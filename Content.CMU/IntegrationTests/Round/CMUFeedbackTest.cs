using System.Numerics;
using Content.Client.IconSmoothing;
using Robust.Client.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Content.IntegrationTests.Fixtures;
using Content.Server.Atmos.EntitySystems;
using Content.Shared.Access.Systems;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.CMU14.util;
using Content.Shared.CMU14.Xenomorphs.Pathogen.MycotoxinInject;
using Content.Shared.CMU14.Xenomorphs.Pathogen.Walker;
using Content.Shared.CombatMode;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage.Systems;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.Foldable;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.PDA;
using Content.Shared.Weapons.Melee;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.Round;

[TestFixture]
public sealed class CMUFeedbackTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    [Test]
    public async Task WalletOnlyPassesThroughTheInsertedId()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var slots = Server.System<ItemSlotsSystem>();
            var ids = Server.System<SharedIdCardSystem>();
            var wallet = SSpawnAtPosition("CMUWallet", map.GridCoords);
            var passport = SSpawnAtPosition("CMUPassportUANorthAmerica", map.GridCoords);
            var id = SSpawnAtPosition("AU14IDCardColonyCMBMarshal", map.GridCoords);
            var carrier = SEntMan.GetComponent<PdaComponent>(wallet);
            Assert.That(slots.TryInsert(wallet, carrier.PenSlot, id, null), Is.False);
            Assert.That(slots.TryInsert(wallet, carrier.PenSlot, passport, null), Is.True);
            Assert.That(ids.TryGetIdCard(wallet, out _), Is.False);
            Assert.That(slots.TryInsert(wallet, carrier.IdSlot, id, null), Is.True);
            Assert.That(ids.TryGetIdCard(wallet, out var visible), Is.True);
            Assert.That(visible.Owner, Is.EqualTo(id));
            Assert.That(slots.TryEject(wallet, carrier.IdSlot, null, out var ejected), Is.True);
            Assert.That(ejected, Is.EqualTo(id));
            Assert.That(ids.TryGetIdCard(wallet, out _), Is.False);
            Assert.That(carrier.PenSlot.Item, Is.EqualTo(passport));
        });
    }

    [Test]
    public async Task SlidingWallOpensAndBurningCashIsConsumed()
    {
        var map = await Pair.CreateTestMap();
        EntityUid wall = default;
        EntityUid cash = default;
        await Server.WaitAssertion(() =>
        {
            wall = SSpawnAtPosition("CMUFalseWall", map.GridCoords);
            Assert.That(Server.System<SharedDoorSystem>().TryOpen(wall), Is.True);
            // A new test map is vacuum, where the ordinary fire system extinguishes burning paper.
            var moles = new float[Atmospherics.AdjustedNumberOfGases];
            moles[(int) Gas.Oxygen] = 21.824779f;
            moles[(int) Gas.Nitrogen] = 82.10312f;
            Server.System<AtmosphereSystem>().SetMapAtmosphere(map.MapUid, false, new GasMixture(moles, Atmospherics.T20C));
            cash = SEntMan.SpawnEntity("RMCSpaceCash500", new MapCoordinates(3, 0, map.MapId));
            var lighter = SSpawnAtPosition("RMCZippo", map.GridCoords);
            Server.System<FlammableSystem>().Ignite(cash, lighter);
            Assert.That(SEntMan.GetComponent<FlammableComponent>(cash).OnFire, Is.True);
        });
        await Pair.RunSeconds(6);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<DoorComponent>(wall).State, Is.EqualTo(DoorState.Open));
            Assert.That(SEntMan.EntityExists(cash), Is.False);
        });
    }

    [TestCase("CMChair")]
    [TestCase("CMChairFolded")]
    public async Task FoldedChairHitRegistersOnHuman(string prototype)
    {
        var map = await Pair.CreateTestMap();
        EntityUid user = default, other = default, chair = default;
        await Server.WaitAssertion(() =>
        {
            user = SSpawnAtPosition("CMMobHuman", map.GridCoords.Offset(new Vector2(0.2f, 0.5f)));
            other = SSpawnAtPosition("CMMobHuman", map.GridCoords.Offset(new Vector2(0.8f, 0.5f)));
            chair = SSpawnAtPosition(prototype, map.GridCoords);
            if (prototype == "CMChair")
            {
                var foldable = SEntMan.GetComponent<FoldableComponent>(chair);
                Assert.That(Server.System<FoldableSystem>().TrySetFolded(chair, foldable, true, user), Is.True);
            }
            Assert.That(SEntMan.GetComponent<TransformComponent>(chair).Anchored, Is.False);
            Assert.That(Server.System<SharedHandsSystem>().TryPickup(user, chair), Is.True);
            Server.System<SharedCombatModeSystem>().SetInCombatMode(user, true);
        });

        // A new pickup has a short cooldown even if the previous hand was empty.
        await Pair.RunSeconds(0.5f);
        await Server.WaitAssertion(() =>
        {
            var health = Server.System<DamageableSystem>();
            var before = health.GetTotalDamage(other);
            Assert.That(Server.System<SharedMeleeWeaponSystem>().AttemptLightAttack(user, chair,
                SEntMan.GetComponent<MeleeWeaponComponent>(chair), other), Is.True);
            Assert.That(health.GetTotalDamage(other), Is.GreaterThan(before));
        });
    }

    [Test]
    public async Task PassiveConversionsObeyTheSameWalkerLimit()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            SSpawnAtPosition("CMUPathogenHive", map.GridCoords);
            var injector = SSpawnAtPosition("CMU14XenoNeomorph", map.GridCoords);
            for (var index = 0; index <= 8; index++)
            {
                var target = SSpawnAtPosition("CMMobHuman", map.GridCoords);
                SEntMan.EventBus.RaiseLocalEvent(target, new CMUMycotoxinInjectDoReanimateEvent(target, injector), broadcast: true);
                Assert.That(SEntMan.HasComponent<CMUPathogenWalkerComponent>(target), Is.EqualTo(index < 8));
            }
        });
    }

    [Test]
    public async Task PmcPlatoonUsesItsOwnRation()
    {
        await Server.WaitAssertion(() =>
            Assert.That(SProtoMan.Index<PlatoonPrototype>("WEYU").Rations?.Id, Is.EqualTo("RMCMREWeYaPMC")));
    }
}

[TestFixture]
public sealed class CMUFalseWallAppearanceTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task ClosedFaceUsesAdjacentConstructedWall()
    {
        var map = await Pair.CreateTestMap();
        EntityUid door = default;
        EntityUid wall = default;
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var grid = SEntMan.GetComponent<MapGridComponent>(map.Grid);
            var tile = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            maps.SetTile(map.Grid, grid, Vector2i.Zero, tile);
            maps.SetTile(map.Grid, grid, Vector2i.Right, tile);
            wall = SSpawnAtPosition("CMWallMetalAlmayer", new EntityCoordinates(map.Grid, 1.5f, 0.5f));
            door = SSpawnAtPosition("CMUFalseWall", new EntityCoordinates(map.Grid, 0.5f, 0.5f));
        });

        await Pair.RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            var uid = ToClientUid(door);
            var sprite = CEntMan.GetComponent<SpriteComponent>(uid);
            var neighbour = CEntMan.GetComponent<IconSmoothComponent>(ToClientUid(wall));
            var update = new IconSmoothingUpdatedEvent();
            CEntMan.EventBus.RaiseLocalEvent(uid, ref update);
            Assert.That(CEntMan.GetComponent<IconSmoothComponent>(uid).StateBase, Is.EqualTo(neighbour.StateBase));
            Assert.That(sprite.LayerData[0].Visible, Is.False);
            Assert.That(sprite.LayerData.Count, Is.GreaterThanOrEqualTo(5));
            Assert.That(sprite.LayerData[1].Visible, Is.True);
        });
    }
}
