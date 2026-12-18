using Content.Shared.CMU14.Dropship.AttachmentPoint;
using Content.Shared.Actions;
using Content.Shared.Buckle.Components;

namespace Content.Server.CMU14.Dropship.AttachmentPoint;

/// <summary>
/// Grants door gunner hang-out/hang-back actions to operators when they buckle into the mount.
/// </summary>
public sealed class GunshipDoorGunnerActionGrantSystem : EntitySystem
{
    [Dependency] private SharedActionsSystem _actions = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<GunshipDoorGunnerActionComponent, StrappedEvent>(OnGunnerStrapped);
        SubscribeLocalEvent<GunshipDoorGunnerActionComponent, UnstrappedEvent>(OnGunnerUnstrapped);
    }

    private void OnGunnerStrapped(Entity<GunshipDoorGunnerActionComponent> gun, ref StrappedEvent args)
    {
        if (!HasComp<ActiveGunshipDoorGunnerComponent>(gun))
            return;

        _actions.AddAction(args.Buckle.Owner, ref gun.Comp.HangOutActionEntity, gun.Comp.HangOutAction, gun.Owner);
        _actions.AddAction(args.Buckle.Owner, ref gun.Comp.HangBackActionEntity, gun.Comp.HangBackAction, gun.Owner);
    }

    private void OnGunnerUnstrapped(Entity<GunshipDoorGunnerActionComponent> gun, ref UnstrappedEvent args)
    {
        _actions.RemoveAction(gun.Comp.HangOutActionEntity);
        _actions.RemoveAction(gun.Comp.HangBackActionEntity);
    }
}
