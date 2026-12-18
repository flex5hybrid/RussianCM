using Robust.Shared.Prototypes;
using Robust.Shared.Spawners;

// ReSharper disable CheckNamespace
namespace Content.Shared._RMC14.Xenonids.Weeds;

public abstract partial class SharedXenoWeedsSystem
{
    // Keep the existing covering (and any attached nest) when stronger weeds take over its tile.
    protected void CMUTransferWallWeeds(EntityUid replaced, Entity<XenoWeedsComponent> replacement,
        Entity<XenoWeedsComponent?> source)
    {
        if (source.Comp == null || !_weedsQuery.TryComp(replaced, out var previous) ||
            previous.LocalWeeded.Count == 0 || _hive.GetHive(replaced)?.Owner != _hive.GetHive(source.Owner)?.Owner)
            return;

        for (var i = previous.LocalWeeded.Count - 1; i >= 0; i--)
        {
            var wall = previous.LocalWeeded[i];
            if (!TryComp<XenoWeedableComponent>(wall, out var weedable) ||
                weedable.Entity is not { } covering ||
                !TryComp<XenoWallWeedsComponent>(covering, out var growth) ||
                (previous.Source != null && growth.Weeds != previous.Source))
                continue;

            previous.LocalWeeded.RemoveAt(i);
            replacement.Comp.LocalWeeded.Add(wall);
            if (growth.Weeds is { } old && _weedsQuery.TryComp(old, out var oldSource))
            {
                oldSource.Spread.Remove(covering);
                Dirty(old, oldSource);
            }

            // The former node may already have scheduled its remaining growth to decay.
            RemComp<TimedDespawnComponent>(covering);
            growth.Weeds = source.Owner;
            source.Comp.Spread.Add(covering);
            Dirty(covering, growth);
        }

        Dirty(replacement);
        Dirty(source.Owner, source.Comp);
    }

    // XenoWeedableComponent is access-locked to this system, CMU picks the wall weed through here
    public void CMUSetWeedableSpawn(Entity<XenoWeedableComponent> ent, EntProtoId? spawn)
    {
        if (ent.Comp.Spawn == spawn)
            return;

        ent.Comp.Spawn = spawn;
        Dirty(ent);
    }
}
