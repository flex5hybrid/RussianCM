using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.Crafting;
using Content.Shared._RMC14.Attachable.Components;
using Content.Shared._RMC14.Attachable.Systems;
using Content.Shared.CMU14.Weapons.Safety;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Wieldable;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.Weapons;

public sealed class CMUAntiqueMusketTest : GameTest
{
    [Test]
    public async Task CraftedCartridgeLoadsAndFiresOneBall()
    {
        var map = await Pair.CreateTestMap();
        EntityUid user = default;
        EntityUid musket = default;
        var hands = Server.System<SharedHandsSystem>();
        var guns = Server.System<SharedGunSystem>();
        await Server.WaitAssertion(() =>
        {
            user = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            musket = SSpawnAtPosition("CMUWeaponAntiqueMusket", map.GridCoords);
            var bayonet = SSpawnAtPosition("CMUMusketBayonet", map.GridCoords);
            var ball = SSpawnAtPosition("CMUMusketBall", map.GridCoords);
            var powder = SSpawnAtPosition("MaterialGunpowder", map.GridCoords);
            Assert.That(guns.CanInsertBallistic((musket, SComp<BallisticAmmoProviderComponent>(musket)), ball), Is.False);

            Assert.That(Server.System<AttachableHolderSystem>().Attach(
                (musket, SComp<AttachableHolderComponent>(musket)), bayonet, user), Is.True);
            Assert.That(Server.System<InventorySystem>().TryEquip(user, musket, "back"), Is.True);
            Assert.That(hands.TryPickupAnyHand(user, ball), Is.True);
            Assert.That(hands.TryPickupAnyHand(user, powder), Is.True);
            Assert.That(Server.System<CraftingSystem>().TryStartCraft(user, "CMUCraftMusketCartridge"), Is.True);
        });

        await Pair.RunSeconds(3.5f);
        await Server.WaitAssertion(() =>
        {
            var cartridge = hands.EnumerateHeld(user).Single();
            Assert.That(SComp<MetaDataComponent>(cartridge).EntityPrototype?.ID, Is.EqualTo("CMUMusketCartridge"));
            SEntMan.EventBus.RaiseLocalEvent(musket, new InteractUsingEvent(user, cartridge, musket, map.GridCoords));
            Assert.That(guns.GetAmmoCount(musket), Is.Zero);
        });

        await Pair.RunSeconds(8.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(guns.GetAmmoCount(musket), Is.EqualTo(1));
            Assert.That(Server.System<InventorySystem>().TryUnequip(user, "back"), Is.True);
            Assert.That(hands.TryPickupAnyHand(user, musket), Is.True);
            Assert.That(Server.System<SharedWieldableSystem>().TryWield(musket, user), Is.True);
            Server.System<CMUGunSafetySystem>().SetSafety(musket, false, playSound: false);
        });

        await Pair.RunSeconds(1f);
        await Server.WaitAssertion(() =>
        {
            var shot = guns.AttemptShoot((musket, SComp<GunComponent>(musket)), user, map.GridCoords.Offset(new Vector2(4, 0)));
            Assert.That(shot, Has.Count.EqualTo(1));
            Assert.That(SComp<MetaDataComponent>(shot![0]).EntityPrototype?.ID, Is.EqualTo("CMUProjectileMusketBall"));
            Assert.That(guns.GetAmmoCount(musket), Is.Zero);
        });
    }
}
