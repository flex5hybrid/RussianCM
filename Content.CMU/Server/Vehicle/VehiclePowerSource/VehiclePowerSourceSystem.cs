using System.Collections.Generic;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Buckle.Components;
using Content.Shared.CMU14.Vehicle;
using Robust.Server.GameStates;

namespace Content.Server.CMU14.Vehicle;

public sealed partial class VehiclePowerSourceServerSystem : EntitySystem
{
    [Dependency] private VehiclePowerSourceSharedSystem _fuel = default!;
    [Dependency] private SharedUserInterfaceSystem _ui = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<VehicleWeaponsOperatorComponent, ExpandPvsEvent>(OnExpandPvs);
    }

    private void OnExpandPvs(Entity<VehicleWeaponsOperatorComponent> ent, ref ExpandPvsEvent args)
    {
        // Interior seats can be on another map. Subscribe the open gauge to its hull alone.
        if (ent.Comp.Vehicle is { } hull && HasComp<VehiclePowerSourceTankComponent>(hull) &&
            !args.Session.ViewSubscriptions.Contains(hull) &&
            TryComp(ent.Owner, out BuckleComponent? buckle) && buckle.BuckledTo is { } seat &&
            _ui.IsUiOpen(seat, VehicleWeaponsUiKey.Key, ent.Owner))
            (args.Entities ??= new List<EntityUid>()).Add(hull);
    }

    public override void Update(float frameTime)
    {
        var tanks = EntityQueryEnumerator<VehiclePowerSourceTankComponent>();
        while (tanks.MoveNext(out var uid, out var tank))
            _fuel.ProcessFuel((uid, tank), frameTime);
    }
}
