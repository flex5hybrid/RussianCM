using Content.Shared._RMC14.Armor;
using Content.Shared.Inventory.Events;
using Content.Shared.Item;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;

namespace Content.Shared._RuMC14.WorkingJoe;

public sealed class RuMCDzhoRestrictionSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<RuMCDzhoRestrictionComponent, PickupAttemptEvent>(OnPickupAttempt);
        SubscribeLocalEvent<RuMCDzhoRestrictionComponent, IsEquippingTargetAttemptEvent>(OnEquipAttempt);
        SubscribeLocalEvent<RuMCDzhoRestrictionComponent, ShotAttemptedEvent>(OnShotAttempted);
    }

    private void OnPickupAttempt(Entity<RuMCDzhoRestrictionComponent> ent, ref PickupAttemptEvent args)
    {
        if (HasComp<GunComponent>(args.Item) && !HasComp<RuMCDzhoSidearmComponent>(args.Item))
            args.Cancel();
    }

    private void OnEquipAttempt(Entity<RuMCDzhoRestrictionComponent> ent, ref IsEquippingTargetAttemptEvent args)
    {
        if (HasComp<CMArmorComponent>(args.Equipment) || HasComp<CMHardArmorComponent>(args.Equipment))
            args.Cancel();
    }

    private void OnShotAttempted(Entity<RuMCDzhoRestrictionComponent> ent, ref ShotAttemptedEvent args)
    {
        if (!HasComp<RuMCDzhoSidearmComponent>(args.Used))
            args.Cancel();
    }
}
