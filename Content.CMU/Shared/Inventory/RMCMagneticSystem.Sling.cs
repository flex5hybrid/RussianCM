using Content.Shared.Hands;

namespace Content.Shared._RMC14.Armor.Magnetic;

public sealed partial class RMCMagneticSystem
{
    private void OnPendingReturnEquipped(Entity<RMCReturnToInventoryComponent> ent, ref GotEquippedHandEvent args)
    {
        if (args.User != ent.Comp.User)
            RemComp<RMCReturnToInventoryComponent>(ent);
    }

    private void OnSlingShutdown(Entity<RMCSlingPouchComponent> ent, ref ComponentShutdown args)
    {
        if (_net.IsClient || ent.Comp.Item is not { } item || TerminatingOrDeleted(item) ||
            !TryComp(item, out RMCSlingPouchItemComponent? link) || link.Pouch != ent.Owner)
            return;

        RemComp<RMCSlingPouchItemComponent>(item);
        RemComp<RMCMagneticItemComponent>(item);
    }

    private void OnSlingItemShutdown(Entity<RMCSlingPouchItemComponent> ent, ref ComponentShutdown args)
    {
        if (_net.IsClient || TerminatingOrDeleted(ent.Comp.Pouch) ||
            !TryComp(ent.Comp.Pouch, out RMCSlingPouchComponent? pouch) || pouch.Item != ent.Owner)
            return;

        pouch.Item = null;
        Dirty(ent.Comp.Pouch, pouch);
    }
}
