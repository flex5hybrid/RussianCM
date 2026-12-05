using Content.Shared._RMC14.Xenonids;
using Content.Shared.Inventory;

namespace Content.Shared._RMC14.Armor;

public sealed partial class CMArmorSystem
{
    private const SlotFlags CMUBodySlots = SlotFlags.OUTERCLOTHING | SlotFlags.INNERCLOTHING;

    /// <summary>
    ///     A hit on a hand or a foot is only checked against the gloves or the shoes. A suit or uniform that lists that
    ///     hand or foot in its <see cref="CMArmorComponent.CoveredZones"/> (a full-body bio suit) protects it as well.
    /// </summary>
    private void CMUAddZoneCoverage(EntityUid ent, ref CMGetArmorEvent ev)
    {
        if (ev.TargetZone is not { } zone || HasComp<XenoComponent>(ent))
            return;

        var missed = CMUBodySlots & ~ev.TargetSlots;
        if (missed == SlotFlags.NONE)
            return;

        var slots = _inventory.GetSlotEnumerator(ent, missed);
        while (slots.NextItem(out var item))
        {
            if (!TryComp(item, out CMArmorComponent? armor) || !armor.CoveredZones.Contains(zone))
                continue;

            ev.ExplosionArmor += armor.ExplosionArmor;
            ev.FrontalArmor += armor.FrontalArmor;
            ev.SideArmor += armor.SideArmor;
            ev.Melee += armor.Melee;
            ev.Bullet += armor.Bullet;
            ev.Bio += armor.Bio;
        }
    }
}
