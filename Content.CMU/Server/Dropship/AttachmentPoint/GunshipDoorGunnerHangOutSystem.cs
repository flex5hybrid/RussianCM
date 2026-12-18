using System.Numerics;
using Content.Shared.Buckle.Components;
using Content.Shared.CMU14.Dropship.AttachmentPoint;
using Robust.Shared.Maths;

namespace Content.Server.CMU14.Dropship.AttachmentPoint;

public sealed class GunshipDoorGunnerHangOutSystem : EntitySystem
{
    [Dependency] private SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<ActiveGunshipDoorGunnerComponent, GunshipDoorGunnerHangOutActionEvent>(OnHangOut);
        SubscribeLocalEvent<ActiveGunshipDoorGunnerComponent, GunshipDoorGunnerHangBackActionEvent>(OnHangBack);
        SubscribeLocalEvent<GunshipDoorGunnerHangingOutComponent, UnstrapAttemptEvent>(OnUnstrapAttempt);
        SubscribeLocalEvent<GunshipDoorGunnerHangingOutComponent, UnstrappedEvent>(OnUnstrapped);
    }

    private void OnHangOut(Entity<ActiveGunshipDoorGunnerComponent> mount, ref GunshipDoorGunnerHangOutActionEvent args)
    {
        if (args.Handled || mount.Comp.HeldDoor == null || HasComp<GunshipDoorGunnerHangingOutComponent>(mount) ||
            !TryComp(args.Performer, out BuckleComponent? buckle) || buckle.BuckledTo != mount.Owner)
            return;

        var xform = Transform(mount);
        var outside = AddComp<GunshipDoorGunnerHangingOutComponent>(mount);
        outside.ReturnCoordinates = xform.Coordinates;
        outside.ReturnRotation = xform.LocalRotation;
        var outward = xform.LocalRotation.ToWorldVec();
        _transform.SetLocalPosition(mount, xform.LocalPosition + outward);
        // Both side mounts face the bow (+Y in the ship's frame) while hanging out.
        _transform.SetLocalRotation(mount, Angle.FromWorldVec(Vector2.UnitY));
        args.Handled = true;
    }

    private void OnHangBack(Entity<ActiveGunshipDoorGunnerComponent> mount, ref GunshipDoorGunnerHangBackActionEvent args)
    {
        if (args.Handled || !TryComp(mount, out GunshipDoorGunnerHangingOutComponent? outside))
            return;

        Restore((mount, outside));
        args.Handled = true;
    }

    private void OnUnstrapAttempt(Entity<GunshipDoorGunnerHangingOutComponent> mount, ref UnstrapAttemptEvent args)
    {
        args.Cancelled = true;
    }

    private void OnUnstrapped(Entity<GunshipDoorGunnerHangingOutComponent> mount, ref UnstrappedEvent args)
    {
        Restore(mount);
    }

    private void Restore(Entity<GunshipDoorGunnerHangingOutComponent> mount)
    {
        if (!TerminatingOrDeleted(mount) && mount.Comp.ReturnCoordinates.IsValid(EntityManager))
        {
            _transform.SetCoordinates(mount, mount.Comp.ReturnCoordinates);
            _transform.SetLocalRotation(mount, mount.Comp.ReturnRotation);
        }

        RemComp<GunshipDoorGunnerHangingOutComponent>(mount);
    }
}
