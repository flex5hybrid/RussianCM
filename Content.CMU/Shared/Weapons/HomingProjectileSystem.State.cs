using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._RMC14.Weapons.Ranged.Homing;

public sealed partial class HomingProjectileSystem
{
    [SubscribeLocalEvent]
    private void OnGetHomingState(Entity<HomingProjectileComponent> ent, ref ComponentGetState args)
    {
        // The target may be deleted between the projectile update and the PVS snapshot.
        var target = TryGetNetEntity(ent.Comp.Target, out var net) ? net.Value : NetEntity.Invalid;
        args.State = new CMUHomingProjectileState(target, ent.Comp.ProjectileSpeed);
    }

    [SubscribeLocalEvent]
    private void OnHandleHomingState(Entity<HomingProjectileComponent> ent, ref ComponentHandleState args)
    {
        if (args.Current is not CMUHomingProjectileState state)
            return;

        ent.Comp.Target = EnsureEntity<HomingProjectileComponent>(state.Target, ent);
        ent.Comp.ProjectileSpeed = state.ProjectileSpeed;
    }
}

[Serializable, NetSerializable]
public sealed class CMUHomingProjectileState(NetEntity target, float projectileSpeed) : ComponentState
{
    public NetEntity Target { get; } = target;
    public float ProjectileSpeed { get; } = projectileSpeed;
}
