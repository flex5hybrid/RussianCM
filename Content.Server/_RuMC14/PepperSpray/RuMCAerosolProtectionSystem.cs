using Content.Shared._RMC14.Clothing;
using Content.Shared._RuMC14.PepperSpray;
using Content.Shared.Clothing.Components;
using Content.Shared.CMU14.GasMask;
using Content.Shared.Inventory;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Storage;

namespace Content.Server._RuMC14.PepperSpray;

public sealed class RuMCAerosolProtectionSystem : EntitySystem
{
    private static readonly string[] FaceSlots = ["mask", "eyes", "head"];

    [Dependency] private SharedGasMaskSystem _gasMask = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private ItemToggleSystem _itemToggle = default!;

    public (bool Eyes, bool Airways) GetProtection(EntityUid wearer)
    {
        if (_gasMask.IsGasBlocked(wearer))
            return (true, true);

        var eyes = false;
        var airways = _gasMask.IsBreathingInternals(wearer);
        foreach (var slot in FaceSlots)
        {
            if (!_inventory.TryGetSlotEntity(wearer, slot, out var item))
                continue;

            if (TryComp<RuMCAerosolProtectionComponent>(item, out var protection) &&
                !(TryComp<MaskComponent>(item, out var mask) && mask.IsToggled))
            {
                eyes |= protection.Eyes;
                if (!airways && protection.Airways)
                {
                    airways = !protection.RequiresFilter ||
                        item is { } gear && _gasMask.HasWorkingAerosolFilter(gear);
                }
            }

            // Helmet-mounted goggles cover the eyes only while lowered.
            if (!eyes && slot == "head" && HasComp<HelmetAccessoryHolderComponent>(item) &&
                TryComp<StorageComponent>(item, out var storage) && storage.Container != null)
            {
                foreach (var accessory in storage.Container.ContainedEntities)
                {
                    if (HasComp<HelmetAccessoryComponent>(accessory) &&
                        TryComp<RuMCAerosolProtectionComponent>(accessory, out var goggles) &&
                        goggles.Eyes && _itemToggle.IsActivated(accessory))
                    {
                        eyes = true;
                        break;
                    }
                }
            }
        }

        return (eyes, airways);
    }
}
