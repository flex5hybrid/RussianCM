using Content.IntegrationTests.Fixtures;
using Content.Server._RuMC14.PepperSpray;
using Content.Shared.CMU14.GasMask;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Inventory;
using Robust.Shared.Prototypes;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests._RuMC14.PepperSpray;

public sealed class AerosolProtectionTest : GameTest
{
    private static readonly EntProtoId Filter = "CMUGasMaskFilter";
    private static readonly EntProtoId Respirator = "RMCMaskKutjevoRespirator";

    [Test]
    public async Task AirwayProtectionEndsWhenCartridgeFails()
    {
        await Server.WaitAssertion(() =>
        {
            var wearer = SEntMan.Spawn("MobHuman");
            var mask = SEntMan.Spawn(Respirator);
            var cartridge = SEntMan.Spawn(Filter);

            try
            {
                Assert.That(SEntMan.System<InventorySystem>().TryEquip(wearer, mask, "mask", silent: true, force: true), Is.True);
                Assert.That(SEntMan.System<ItemSlotsSystem>().TryInsert(mask, "filter", cartridge, user: null), Is.True);
                var aerosols = SEntMan.System<RuMCAerosolProtectionSystem>();
                Assert.That(aerosols.GetProtection(wearer), Is.EqualTo((false, true)));

                var filter = SEntMan.GetComponent<GasMaskFilterComponent>(cartridge);
                SEntMan.System<SharedGasMaskSystem>().DamageFilter(cartridge, filter, filter.BaseIntegrity);
                Assert.That(aerosols.GetProtection(wearer), Is.EqualTo((false, false)));
            }
            finally
            {
                SEntMan.DeleteEntity(wearer);
                SEntMan.DeleteEntity(mask);
                SEntMan.DeleteEntity(cartridge);
            }
        });
    }

    [TestCase("ClothingMaskGas", "mask", true, true)]
    [TestCase("ClothingMaskBreath", "mask", false, true)]
    [TestCase("ClothingEyesGlassesChemical", "eyes", true, false)]
    [TestCase("ClothingEyesGlassesSunglasses", "eyes", false, false)]
    [TestCase("CMMaskSterile", "mask", false, false)]
    [TestCase("CMMaskGas", "mask", true, false)]
    [TestCase("RMCMaskKutjevoRespirator", "mask", false, false)]
    public async Task WornEquipmentProvidesOnlyItsSpecifiedCoverage(string prototype, string slot, bool eyes, bool airways)
    {
        await Server.WaitAssertion(() =>
        {
            var wearer = SEntMan.Spawn("MobHuman");
            var equipment = SEntMan.Spawn(prototype);
            try
            {
                Assert.That(SEntMan.System<InventorySystem>().TryEquip(wearer, equipment, slot, silent: true, force: true),
                    Is.True);
                Assert.That(SEntMan.System<RuMCAerosolProtectionSystem>().GetProtection(wearer), Is.EqualTo((eyes, airways)));
            }
            finally
            {
                SEntMan.DeleteEntity(wearer);
                SEntMan.DeleteEntity(equipment);
            }
        });
    }
}
