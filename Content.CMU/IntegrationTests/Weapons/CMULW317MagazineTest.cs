using Content.IntegrationTests.Fixtures;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;

namespace Content.IntegrationTests.CMU14.Weapons;

public sealed class CMULW317MagazineTest : GameTest
{
    [Test]
    public async Task StandardAndResupplyMagazinesReloadOnlyTheirOwnRounds()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var guns = Server.System<SharedGunSystem>();
            var rifle = SSpawnAtPosition("CMUWeaponRifleLW317", map.GridCoords);
            var slots = Server.System<ItemSlotsSystem>();
            Assert.That(slots.TryEject((rifle, null), SharedGunSystem.MagazineSlot, null, out var startingMag), Is.True);
            var standard = startingMag!.Value;
            var ap = SSpawnAtPosition("CMUMagazineSMGLW317AP", map.GridCoords);
            var poison = SSpawnAtPosition("CMUMagazineSMGLW317Poison", map.GridCoords);

            EntityUid UnloadOne(EntityUid magazine)
            {
                var ammo = new List<(EntityUid? Entity, IShootable Shootable)>();
                SEntMan.EventBus.RaiseLocalEvent(magazine, new TakeAmmoEvent(1, ammo, map.GridCoords, null));
                Assert.That(ammo, Has.Count.EqualTo(1));
                return ammo[0].Entity!.Value;
            }

            var ballRound = UnloadOne(standard);
            var apRound = UnloadOne(ap);
            var poisonRound = UnloadOne(poison);
            Assert.That(SComp<MetaDataComponent>(ballRound).EntityPrototype!.ID, Is.EqualTo("CMUCartridgeRifle6x38"));
            Assert.That(SComp<MetaDataComponent>(apRound).EntityPrototype!.ID, Is.EqualTo("CMUCartridgeRifle6x38AP"));
            Assert.That(SComp<MetaDataComponent>(poisonRound).EntityPrototype!.ID, Is.EqualTo("CMUCartridgeRifle6x38Poison"));

            bool Reload(EntityUid magazine, EntityUid round) =>
                guns.TryBallisticInsert((magazine, SComp<BallisticAmmoProviderComponent>(magazine)), round, null);

            Assert.That(Reload(standard, apRound), Is.False);
            Assert.That(Reload(ap, ballRound), Is.False);
            Assert.That(Reload(poison, ballRound), Is.False);
            Assert.That(Reload(poison, apRound), Is.False);
            Assert.That(Reload(standard, poisonRound), Is.False);
            Assert.That(Reload(ap, poisonRound), Is.False);
            foreach (var foreignAmmo in new[] { "CMCartridgeRifle10x24mm", "CMCartridgeRifle10x24mmAP" })
            {
                var round = SSpawnAtPosition(foreignAmmo, map.GridCoords);
                Assert.That(Reload(standard, round), Is.False);
                Assert.That(Reload(ap, round), Is.False);
                Assert.That(Reload(poison, round), Is.False);
            }

            Assert.That(Reload(standard, ballRound), Is.True);
            Assert.That(Reload(ap, apRound), Is.True);
            Assert.That(Reload(poison, poisonRound), Is.True);
        });
    }
}
