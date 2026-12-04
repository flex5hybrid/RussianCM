using Content.Shared.Buckle.Components;
using Content.Shared.Doors;
using Robust.Shared.Physics.Events;

namespace Content.Shared.CMU14.Dropship.AttachmentPoint;

public sealed class GunshipDoorGunnerDoorSystem : EntitySystem
{
    public override void Initialize()
    {
        SubscribeLocalEvent<GunshipDoorGunnerHeldOpenComponent, BeforeDoorClosedEvent>(OnBeforeClosed);
        SubscribeLocalEvent<GunshipDoorGunnerHeldOpenComponent, BeforeDoorAutoCloseEvent>(OnBeforeAutoClose);
        SubscribeLocalEvent<GunshipDoorGunnerHeldOpenComponent, PreventCollideEvent>(OnPreventCollide);
    }

    private void OnPreventCollide(Entity<GunshipDoorGunnerHeldOpenComponent> door, ref PreventCollideEvent args)
    {
        // The opening hatch still has a solid fixture for the first part of its animation.
        if (TryComp(args.OtherEntity, out BuckleComponent? buckle) &&
            buckle.BuckledTo is { } mount && door.Comp.Holders.Contains(mount))
            args.Cancelled = true;
    }

    private void OnBeforeClosed(Entity<GunshipDoorGunnerHeldOpenComponent> ent, ref BeforeDoorClosedEvent args)
    {
        // The client must reject predicted closing before it starts the door animation.
        if (ent.Comp.HeldOpen)
            args.Cancel();
    }

    private void OnBeforeAutoClose(Entity<GunshipDoorGunnerHeldOpenComponent> ent, ref BeforeDoorAutoCloseEvent args)
    {
        if (ent.Comp.HeldOpen)
            args.Cancel();
    }
}
