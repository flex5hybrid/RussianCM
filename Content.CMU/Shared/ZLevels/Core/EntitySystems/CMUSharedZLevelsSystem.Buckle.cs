using Content.Shared.CMU14.ZLevels.Core.Components;
using Content.Shared.Buckle.Components;

namespace Content.Shared.CMU14.ZLevels.Core.EntitySystems;

public abstract partial class CMUSharedZLevelsSystem
{
    private void InitBuckle()
    {
        SubscribeLocalEvent<CMUZPhysicsComponent, BuckledEvent>(OnZPhysicsBuckled);
        SubscribeLocalEvent<CMUZPhysicsComponent, UnbuckledEvent>(OnZPhysicsUnbuckled);
    }

    private void OnZPhysicsBuckled(Entity<CMUZPhysicsComponent> ent, ref BuckledEvent args)
    {
        SyncZPhysicsWithStrap(ent, args.Strap.Owner);
        RemCompDeferred<CMUZFallingComponent>(ent.Owner);
    }

    private void OnZPhysicsUnbuckled(Entity<CMUZPhysicsComponent> ent, ref UnbuckledEvent args)
    {
        SyncZPhysicsWithStrap(ent, args.Strap.Owner);

        Entity<CMUZPhysicsComponent?> nullableEnt = (ent.Owner, ent.Comp);
        WakeZPhysics(nullableEnt);
    }

    private void SyncZPhysicsWithStrap(Entity<CMUZPhysicsComponent> ent, EntityUid strap)
    {
        // Static straps have no Z component. Their occupants are at the grid
        // surface and must not retain a previous fall or stair offset.
        TryComp<CMUZPhysicsComponent>(strap, out var strapZPhysics);

        var oldVelocity = ent.Comp.Velocity;
        var oldHeight = ent.Comp.LocalPosition;

        ent.Comp.Velocity = strapZPhysics?.Velocity ?? 0;
        ent.Comp.LocalPosition = strapZPhysics?.LocalPosition ?? 0;
        DirtyZPhysics(ent.Owner, ent.Comp, oldVelocity, oldHeight);
    }
}
