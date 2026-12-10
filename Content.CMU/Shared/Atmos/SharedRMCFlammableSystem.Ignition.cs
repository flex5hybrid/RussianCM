using Content.Shared.Atmos.Components;
using Content.Shared.Damage.Systems;

namespace Content.Shared._RMC14.Atmos;

public abstract partial class SharedRMCFlammableSystem
{
    private readonly List<Entity<RMCIgniteOnCollideComponent>> _cmuIgnitionSources = [];

    private void OnTileFireImpact(Entity<FlammableComponent> ent, ref DamageChangedEvent args)
    {
        // Direct collision damage carries the flame as its origin. Walking and burn ticks do not.
        if (args.DamageIncreased && _tileFireQuery.HasComp(args.Origin))
            EnsureComp<SteppingOnFireComponent>(ent).StandingDamageScale = 0.5f;
    }

    private void OnBurningMoved(Entity<OnFireComponent> ent, ref MoveEvent args)
    {
        // A sleeping body can re-enter a flame without a new physics contact event.
        if (!args.OnlyRotation && !HasComp<SteppingOnFireComponent>(ent)
            && _rmcMap.HasAnchoredEntityEnumerator<TileFireComponent>(args.NewPosition))
            EnsureComp<SteppingOnFireComponent>(ent);
    }
}
