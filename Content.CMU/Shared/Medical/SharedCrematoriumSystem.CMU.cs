using Content.Shared._RMC14.Medical.Unrevivable;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Containers;

namespace Content.Shared.Morgue;

public abstract partial class SharedCrematoriumSystem
{
    [Dependency] private MobStateSystem _cmuMobState = default!;
    [Dependency] private RMCUnrevivableSystem _cmuUnrevivable = default!;

    protected bool CMUProtectedOccupant(EntityUid uid)
    {
        if (HasComp<MobStateComponent>(uid) &&
            (!_cmuMobState.IsDead(uid) || HasComp<RMCRevivableComponent>(uid) && !_cmuUnrevivable.IsUnrevivable(uid)))
            return true;

        if (!TryComp<ContainerManagerComponent>(uid, out var manager))
            return false;

        // Check body bags and other nested storage before destroying the outer container.
        foreach (var container in _container.GetAllContainers(uid, manager))
        foreach (var child in container.ContainedEntities)
        {
            if (CMUProtectedOccupant(child))
                return true;
        }

        return false;
    }
}
