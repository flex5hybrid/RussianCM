using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Antag;
using Content.Shared.Clothing;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Storage;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.Round.Antags;

public sealed class DrugDealerGearTest : GameTest
{
    [Test]
    public async Task DealerWithJobBackpackReceivesSaleableStock()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var dealer = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var backpack = SSpawnAtPosition("CMSatchel", map.GridCoords);
            var inventory = Server.System<InventorySystem>();
            Assert.That(inventory.TryEquip(dealer, backpack, "back", silent: true, force: true), Is.True);

            var role = SProtoMan.Index<AntagSpecifierPrototype>("DrugDealer");
            Server.System<LoadoutSystem>().Equip(dealer, [role.StartingGear!.Value], role.RoleLoadout);

            Assert.That(inventory.TryGetSlotEntity(dealer, "back", out var worn), Is.True);
            Assert.That(worn, Is.EqualTo(backpack));
            string? Prototype(EntityUid item) => SComp<MetaDataComponent>(item).EntityPrototype?.ID;
            var satchel = Server.System<SharedHandsSystem>().EnumerateHeld(dealer)
                .Single(item => Prototype(item) == "CMUDrugDealerDrugBackpack");
            var contents = SComp<StorageComponent>(satchel).Container.ContainedEntities;
            Assert.That(contents.Select(Prototype), Does.Contain("CMUDrugDealerChemKit"));
            Assert.That(contents.Select(Prototype), Does.Contain("CMUDrugCookingKit"));
            Assert.That(contents.Select(Prototype), Does.Contain("Joint"));
            var bottle = contents.First(item => Prototype(item) == "AU14DrugDealerDrugBottle");
            Assert.That(SComp<StorageComponent>(bottle).Container.ContainedEntities.Select(Prototype),
                Does.Contain("AU14PillSpeedDemon"));
        });
    }
}
