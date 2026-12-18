using Content.Server.Explosion.EntitySystems;
using Content.Shared._RMC14.Explosion;
using Content.Shared.Explosion.Components;
using Content.Shared.Trigger;
using Content.Shared.Trigger.Systems;

namespace Content.Server._RMC14.Explosion;

public sealed partial class RMCBreachingChargeTriggerSystem : EntitySystem
{
    [Dependency] private ExplosionSystem _explosion = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<RMCBreachingChargeComponent, TriggerEvent>(OnTrigger);
    }

    private void OnTrigger(Entity<RMCBreachingChargeComponent> ent, ref TriggerEvent args)
    {
        // cmu edit start: only the breaching timer's trigger key detonates the charge, and the handled flag is not
        // checked because the ProjectileGrenade payload on the same charge also marks this trigger as handled.
        if (args.Key != null && args.Key != TriggerSystem.DefaultTriggerKey)
            return;

        if (!ent.Comp.DirectionSet || !TryComp(ent, out ExplosiveComponent? explosive))
            return;
        // cmu edit end

        var throwDirection = _transform.GetWorldRotation(ent).ToWorldVec();
        _explosion.TriggerExplosive(ent, explosive, user: args.User, throwDirection: throwDirection);
        args.Handled = true;
    }
}
