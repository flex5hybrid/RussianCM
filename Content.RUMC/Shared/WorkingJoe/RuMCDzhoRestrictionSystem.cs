using Content.Shared._RMC14.Armor;
using Content.Shared.Inventory.Events;

namespace Content.Shared._RuMC14.WorkingJoe;

public sealed class RuMCDzhoRestrictionSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<RuMCDzhoRestrictionComponent, IsEquippingTargetAttemptEvent>(OnEquipAttempt);
    }

    private void OnEquipAttempt(Entity<RuMCDzhoRestrictionComponent> ent, ref IsEquippingTargetAttemptEvent args)
    {
        if (HasComp<CMArmorComponent>(args.Equipment) || HasComp<CMHardArmorComponent>(args.Equipment))
            args.Cancel();
    }
}
